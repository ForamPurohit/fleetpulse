using System.Net;
using System.Net.Http.Json;
using FleetPulse.IntegrationTests.Infrastructure;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

[Collection(FleetCollection.Name)]
public class GeofenceApiTests(FleetFixture fx)
{
    private sealed record Zone(Guid Id, string Name, string Kind, double[][] Coordinates);
    private sealed record Created(Guid Id);

    private static object Square(string name, string kind, double lat, double lng, double size = 0.01) => new
    {
        name,
        kind,
        coordinates = new[] { new[] { lat, lng }, new[] { lat, lng + size }, new[] { lat - size, lng + size }, new[] { lat - size, lng } },
    };

    [Fact]
    public async Task Lists_the_seeded_zones_with_lat_lng_outlines()
    {
        var zones = await fx.Api.Viewer().GetAsync<List<Zone>>("/api/geofences");

        zones.Select(z => z.Kind).Should().Contain(new[] { "Depot", "Customer", "Restricted" });
        var depot = zones.Single(z => z.Name == "Mississauga depot");
        depot.Coordinates.Should().HaveCount(5, "rings are closed, so the first point repeats");
        depot.Coordinates[0][0].Should().BeApproximately(43.648, 1e-6, "coordinates are [lat, lng] for Leaflet");
    }

    public static TheoryData<object> InvalidZones => new()
    {
        new { name = "Too few", kind = "Customer", coordinates = new[] { new[] { 43.7, -79.4 }, new[] { 43.71, -79.4 } } },
        new { name = "", kind = "Customer", coordinates = new[] { new[] { 43.7, -79.4 }, new[] { 43.71, -79.4 }, new[] { 43.71, -79.41 } } },
        new { name = "Out of range", kind = "Customer", coordinates = new[] { new[] { 95.0, -79.4 }, new[] { 43.71, -79.4 }, new[] { 43.71, -79.41 } } },
        new { name = "Bow tie", kind = "Customer", coordinates = new[] { new[] { 43.70, -79.40 }, new[] { 43.71, -79.39 }, new[] { 43.70, -79.39 }, new[] { 43.71, -79.40 } } },
        new { name = "Three numbers", kind = "Customer", coordinates = new[] { new[] { 43.7, -79.4, 1 }, new[] { 43.71, -79.4 }, new[] { 43.71, -79.41 } } },
    };

    [Theory]
    [MemberData(nameof(InvalidZones))]
    public async Task Rejects_invalid_outlines(object zone)
    {
        (await fx.Api.Dispatcher().PostAsJsonAsync("/api/geofences", zone, Json)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Viewers_cannot_create_or_delete_zones()
    {
        var viewer = fx.Api.Viewer();
        (await viewer.PostAsJsonAsync("/api/geofences", Square("Nope", "Customer", 43.9, -79.9), Json)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync($"/api/geofences/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Dispatcher_can_create_and_delete_a_zone()
    {
        var dispatcher = fx.Api.Dispatcher();

        var create = await dispatcher.PostAsJsonAsync("/api/geofences", Square("Brampton yard", "Depot", 43.73, -79.76), Json);
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await create.ReadAsync<Created>()).Id;
        (await dispatcher.GetAsync<List<Zone>>("/api/geofences")).Should().Contain(z => z.Id == id && z.Name == "Brampton yard");

        (await dispatcher.DeleteAsync($"/api/geofences/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await dispatcher.GetAsync<List<Zone>>("/api/geofences")).Should().NotContain(z => z.Id == id);
        (await dispatcher.DeleteAsync($"/api/geofences/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task New_zone_is_enforced_on_the_next_ping()
    {
        var dispatcher = fx.Api.Dispatcher();
        await dispatcher.PostAsJsonAsync("/api/geofences", Square("Scarborough bluffs (restricted)", "Restricted", 43.715, -79.235), Json);

        var when = DateTimeOffset.UtcNow;
        await fx.Api.Device().SendAsync(Ping("TRK-103", (43.710, -79.230), when: when));
        await dispatcher.WaitForLiveAsync("TRK-103", when);

        (await dispatcher.AlertsAsync("TRK-103")).Should().Contain(a =>
            a.Type == "RestrictedZone" && a.Message == "TRK-103 entered Scarborough bluffs (restricted)");
    }

    [Fact]
    public async Task Deleted_zone_no_longer_raises_alerts()
    {
        var dispatcher = fx.Api.Dispatcher();
        var create = await dispatcher.PostAsJsonAsync("/api/geofences", Square("Temporary closure", "Restricted", 43.95, -79.95), Json);
        var id = (await create.ReadAsync<Created>()).Id;
        await dispatcher.DeleteAsync($"/api/geofences/{id}");

        var when = DateTimeOffset.UtcNow;
        await fx.Api.Device().SendAsync(Ping("TRK-104", (43.945, -79.945), when: when));
        await dispatcher.WaitForLiveAsync("TRK-104", when);

        (await dispatcher.AlertsAsync("TRK-104")).Should().NotContain(a => a.Message.Contains("Temporary closure"));
    }
}
