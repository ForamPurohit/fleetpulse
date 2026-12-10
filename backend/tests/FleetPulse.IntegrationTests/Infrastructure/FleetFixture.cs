using FleetPulse.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace FleetPulse.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostGIS and Redis containers plus one in-memory API (with its telemetry processor running).
/// Docker must be running. Tests in this collection run one after another, and each test drives
/// its own vehicles so results don't depend on test order.
/// </summary>
public sealed class FleetFixture : IAsyncLifetime
{
    public const string DeviceKey = "test-device-key";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgis/postgis:16-3.4-alpine")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();

    public ApiFactory Api { get; private set; } = null!;
    public string RedisConnection => _redis.GetConnectionString();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());

        // Read by WebApplication.CreateBuilder, before Program.cs wires up EF Core, Redis and SignalR.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("Redis__Connection", RedisConnection);
        Environment.SetEnvironmentVariable("Telemetry__DeviceKey", DeviceKey);

        Api = new ApiFactory();
        _ = Api.Server;   // boot: creates PostGIS schema and seeds GTA demo data
    }

    public async Task DisposeAsync()
    {
        await Api.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
    }

    public async Task<T> WithDbAsync<T>(Func<FleetDbContext, Task<T>> work)
    {
        using var scope = Api.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<FleetDbContext>());
    }
}

[CollectionDefinition(Name)]
public sealed class FleetCollection : ICollectionFixture<FleetFixture>
{
    public const string Name = "FleetPulse";
}
