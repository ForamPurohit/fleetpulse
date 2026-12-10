using FleetPulse.IntegrationTests.Infrastructure;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

/// <summary>Geofence and speeding alerts produced by the telemetry processor.</summary>
[Collection(FleetCollection.Name)]
public class AlertTests(FleetFixture fx)
{
    private async Task Drive(string code, (double, double) at, double speed = 40)
    {
        var when = DateTimeOffset.UtcNow;
        await fx.Api.Device().SendAsync(Ping(code, at, speed, when: when));
        await fx.Api.Dispatcher().WaitForLiveAsync(code, when);
    }

    [Fact]
    public async Task Entering_and_leaving_a_restricted_zone_raises_one_alert_each()
    {
        var dispatcher = fx.Api.Dispatcher();
        await Drive("TRK-105", Places.Open);

        await Drive("TRK-105", Places.PearsonAirside);
        await Drive("TRK-105", (Places.PearsonAirside.Lat + 0.002, Places.PearsonAirside.Lng));   // still inside
        await Drive("TRK-105", Places.Open);

        var alerts = await dispatcher.AlertsAsync("TRK-105");
        alerts.Where(a => a.Type == "RestrictedZone").Should().ContainSingle()
            .Which.Message.Should().Be("TRK-105 entered Pearson airside (restricted)");
        alerts.Where(a => a.Type == "GeofenceExit").Should().ContainSingle()
            .Which.Message.Should().Contain("left Pearson airside");
    }

    [Fact]
    public async Task Entering_a_customer_zone_raises_an_enter_alert()
    {
        await Drive("TRK-102", Places.Open);
        await Drive("TRK-102", Places.Downtown);

        (await fx.Api.Dispatcher().AlertsAsync("TRK-102"))
            .Should().Contain(a => a.Type == "GeofenceEnter" && a.Message == "TRK-102 entered Downtown customer zone");
    }

    [Fact]
    public async Task Speeding_alert_fires_when_crossing_the_limit_not_on_every_ping()
    {
        var dispatcher = fx.Api.Dispatcher();
        await Drive("TRK-106", Places.Open, speed: 60);
        var before = (await dispatcher.AlertsAsync("TRK-106")).Count(a => a.Type == "Speeding");

        await Drive("TRK-106", Places.Open, speed: 130);
        await Drive("TRK-106", Places.Open, speed: 135);   // still speeding: no new alert
        await Drive("TRK-106", Places.Open, speed: 70);
        await Drive("TRK-106", Places.Open, speed: 120);   // crosses again: new alert

        var speeding = (await dispatcher.AlertsAsync("TRK-106")).Where(a => a.Type == "Speeding").ToList();
        speeding.Should().HaveCount(before + 2);
        speeding[0].Message.Should().Be("TRK-106 is doing 120 km/h");
    }
}
