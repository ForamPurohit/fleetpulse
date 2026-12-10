using System.Net;
using FleetPulse.Api.Telemetry;
using FleetPulse.IntegrationTests.Infrastructure;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

[Collection(FleetCollection.Name)]
public class TelemetryIngestionTests(FleetFixture fx)
{
    private sealed record TrailPoint(double Lat, double Lng, double SpeedKph, double Heading, DateTimeOffset RecordedAt);

    [Fact]
    public async Task Requires_a_valid_device_key()
    {
        (await fx.Api.Anonymous().SendAsync(Ping("TRK-101", Places.Open))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await fx.Api.Device("wrong-key").SendAsync(Ping("TRK-101", Places.Open))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task User_tokens_are_not_accepted_in_place_of_a_device_key()
    {
        (await fx.Api.Dispatcher().SendAsync(Ping("TRK-101", Places.Open))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    public static TheoryData<object> InvalidPings => new()
    {
        new { vehicleCode = "", lat = 43.7, lng = -79.4, speedKph = 10, heading = 0, recordedAt = DateTimeOffset.UtcNow },
        new { vehicleCode = "TRK-101", lat = 91.0, lng = -79.4, speedKph = 10, heading = 0, recordedAt = DateTimeOffset.UtcNow },
        new { vehicleCode = "TRK-101", lat = 43.7, lng = -181.0, speedKph = 10, heading = 0, recordedAt = DateTimeOffset.UtcNow },
        new { vehicleCode = "TRK-101", lat = 43.7, lng = -79.4, speedKph = 400, heading = 0, recordedAt = DateTimeOffset.UtcNow },
        new { vehicleCode = "TRK-101", lat = 43.7, lng = -79.4, speedKph = 10, heading = 0, recordedAt = DateTimeOffset.UtcNow.AddHours(1) },
    };

    [Theory]
    [MemberData(nameof(InvalidPings))]
    public async Task Rejects_invalid_pings(object ping)
    {
        (await fx.Api.Device().SendAsync(ping)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Rejects_empty_and_oversized_batches()
    {
        (await fx.Api.Device().SendAsync()).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var tooMany = Enumerable.Range(0, 1001).Select(_ => Ping("TRK-101", Places.Open)).ToArray();
        (await fx.Api.Device().SendAsync(tooMany)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Accepted_ping_updates_live_state_and_is_stored_as_history()
    {
        var at = DateTimeOffset.UtcNow;
        var response = await fx.Api.Device().SendAsync(Ping("TRK-101", (43.7011, -79.4122), speed: 55, heading: 270, when: at));
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var dispatcher = fx.Api.Dispatcher();
        await dispatcher.WaitForLiveAsync("TRK-101", at);

        var live = (await dispatcher.GetAsync<List<VehicleLive>>("/api/vehicles/live")).Single(v => v.Code == "TRK-101");
        live.Lat.Should().BeApproximately(43.7011, 1e-6);
        live.Lng.Should().BeApproximately(-79.4122, 1e-6);
        live.SpeedKph.Should().Be(55);
        live.Heading.Should().Be(270);
        live.DriverName.Should().Be("Priya Sharma");

        var trail = await dispatcher.GetAsync<List<TrailPoint>>($"/api/vehicles/{live.Id}/trail?minutes=5");
        trail.Should().Contain(p => Math.Abs(p.Lat - 43.7011) < 1e-6 && p.Heading == 270);
    }

    [Fact]
    public async Task Batch_with_several_pings_keeps_all_history_and_shows_the_latest()
    {
        // Ten minutes back: a time slot no other test uses, since the others ping TRK-106 at "now".
        // (Late-arriving history like this is realistic: devices upload backlogs after losing signal.)
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-10);
        await fx.Api.Device().SendAsync(
            Ping("TRK-106", (43.71, -79.50), when: t0.AddSeconds(4)),   // newest, sent first on purpose
            Ping("TRK-106", (43.70, -79.50), when: t0),
            Ping("TRK-106", (43.705, -79.50), when: t0.AddSeconds(2)));

        var dispatcher = fx.Api.Dispatcher();
        await dispatcher.WaitForLiveAsync("TRK-106", t0.AddSeconds(4));

        var live = (await dispatcher.GetAsync<List<VehicleLive>>("/api/vehicles/live")).Single(v => v.Code == "TRK-106");
        live.Lat.Should().BeApproximately(43.71, 1e-6);

        var trail = await dispatcher.GetAsync<List<TrailPoint>>($"/api/vehicles/{live.Id}/trail?minutes=15");
        trail.Where(p => p.RecordedAt >= t0.AddMilliseconds(-1) && p.RecordedAt <= t0.AddSeconds(4).AddMilliseconds(1)).Select(p => p.Lat)   // only this test's pings
            .Should().Equal(new[] { 43.70, 43.705, 43.71 }, (a, b) => Math.Abs(a - b) < 1e-6, "the trail is ordered by time");
    }

    [Fact]
    public async Task Pings_for_unknown_vehicles_are_accepted_but_ignored()
    {
        (await fx.Api.Device().SendAsync(Ping("GHOST-1", Places.Open))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await Task.Delay(1000);

        (await fx.Api.Dispatcher().GetAsync<List<VehicleLive>>("/api/vehicles/live")).Should().NotContain(v => v.Code == "GHOST-1");
    }

    [Fact]
    public async Task Live_view_requires_sign_in()
    {
        (await fx.Api.Anonymous().GetAsync("/api/vehicles/live")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await fx.Api.Viewer().GetAsync("/api/vehicles/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
