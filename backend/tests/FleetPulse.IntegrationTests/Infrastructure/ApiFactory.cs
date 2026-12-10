using FleetPulse.Api.Hubs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FleetPulse.IntegrationTests.Infrastructure;

/// <summary>Hosts the real API in memory with Keycloak replaced by a header-driven test scheme.</summary>
public sealed class ApiFactory : WebApplicationFactory<FleetHub>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(UseTestAuth);
    }

    public static void UseTestAuth(IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        services.Configure<AuthenticationOptions>(o =>
        {
            o.DefaultScheme = TestAuthHandler.SchemeName;
            o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
            o.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            o.DefaultForbidScheme = TestAuthHandler.SchemeName;
        });
    }

    public HttpClient Dispatcher() => As("dispatch", "fleet-dispatcher");
    public HttpClient Viewer() => As("viewer", "fleet-viewer");
    public HttpClient Anonymous() => CreateClient();

    public HttpClient Device(string key = FleetFixture.DeviceKey)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Key", key);
        return client;
    }

    private HttpClient As(string user, string role)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", user);
        client.DefaultRequestHeaders.Add("X-Test-Roles", role);
        return client;
    }
}
