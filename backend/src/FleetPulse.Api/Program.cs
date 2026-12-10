using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FleetPulse.Api.Data;
using FleetPulse.Api.Endpoints;
using FleetPulse.Api.Hubs;
using FleetPulse.Api.Security;
using FleetPulse.Api.Telemetry;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

await builder.Configuration.AddVaultSecretsAsync("fleetpulse");

// ---- Data ----
builder.Services.AddDbContext<FleetDbContext>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("Default"),
    npg => npg.UseNetTopologySuite().EnableRetryOnFailure(3)));

var redisConnection = builder.Configuration["Redis:Connection"] ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));

// ---- Telemetry pipeline ----
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<TelemetryQueue>();
builder.Services.AddSingleton<LiveStateStore>();
builder.Services.AddSingleton<GeofenceCache>();
builder.Services.AddHostedService<TelemetryProcessor>();

// ---- Real-time: SignalR with Redis backplane so several API replicas share connections ----
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .AddStackExchangeRedis(redisConnection, o => o.Configuration.ChannelPrefix = RedisChannel.Literal("fleetpulse"));

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---- Auth: Keycloak ----
var kc = builder.Configuration.GetSection("Keycloak");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MetadataAddress = $"{kc["InternalUrl"]}/realms/{kc["Realm"]}/.well-known/openid-configuration";
        o.RequireHttpsMetadata = builder.Environment.IsProduction();
        o.MapInboundClaims = false;
        o.TokenValidationParameters.ValidIssuer = $"{kc["PublicUrl"]}/realms/{kc["Realm"]}";
        o.TokenValidationParameters.ValidAudience = kc["Audience"];
        o.TokenValidationParameters.RoleClaimType = "roles";
        o.TokenValidationParameters.NameClaimType = "preferred_username";

        // Browsers cannot set headers on WebSocket upgrades, so SignalR sends the token in the query string.
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.CanView, p => p.RequireRole(Roles.Dispatcher, Roles.Viewer))
    .AddPolicy(Policies.CanDispatch, p => p.RequireRole(Roles.Dispatcher));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ---- Observability: OpenTelemetry -> SigNoz ----
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("fleetpulse-api"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()
        .AddSource("FleetPulse.Telemetry")
        .AddSource("Npgsql")   // Npgsql's built-in ActivitySource
        .AddOtlpExporter())
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());

var app = builder.Build();

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapHub<FleetHub>("/hubs/fleet");
app.MapFleetApi();
app.MapReports();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
    for (var attempt = 1; ; attempt++)
    {
        // Replace EnsureCreated with EF Core migrations before production.
        try { await db.Database.EnsureCreatedAsync(); break; }
        catch when (attempt < 10) { await Task.Delay(2000); }
    }
    await SeedData.SeedAsync(db, app.Services.GetRequiredService<TimeProvider>());
}

app.Run();

public partial class Program { }
