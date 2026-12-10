using System.Net;
using FleetPulse.Api.Reports;
using FleetPulse.IntegrationTests.Infrastructure;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

[Collection(FleetCollection.Name)]
public class ReportTests(FleetFixture fx)
{
    [Fact]
    public async Task Scorecard_measures_distance_and_penalises_speeding()
    {
        // Ten pings, 4 s apart, ~220 m apart, at 120 km/h on the 401.
        var start = DateTimeOffset.UtcNow.AddSeconds(-45);
        var pings = Enumerable.Range(0, 10)
            .Select(i => Ping("TRK-105", (43.7600 + i * 0.002, -79.5000), speed: 120, when: start.AddSeconds(i * 4)))
            .ToArray();
        await fx.Api.Device().SendAsync(pings);
        await fx.Api.Dispatcher().WaitForLiveAsync("TRK-105", start.AddSeconds(36));

        var cards = await fx.Api.Dispatcher().GetAsync<List<DriverScorecard>>("/api/reports/drivers?hours=1");
        var card = cards.Single(c => c.Code == "TRK-105");

        card.DistanceKm.Should().BeGreaterThan(1.5);
        card.SpeedingMinutes.Should().BeGreaterThan(0);
        card.MaxSpeedKph.Should().BeGreaterOrEqualTo(120);
        card.Score.Should().BeLessThan(100);
        card.Notes.Should().Contain(n => n.Contains("above 100 km/h"));
    }

    [Fact]
    public async Task Scorecard_lists_every_vehicle_worst_first()
    {
        var cards = await fx.Api.Viewer().GetAsync<List<DriverScorecard>>("/api/reports/drivers?hours=24");

        cards.Should().HaveCount(6);
        cards.Select(c => c.Score).Should().BeInAscendingOrder();
        cards.Should().OnlyContain(c => c.Score >= 0 && c.Score <= 100 && c.Notes.Count > 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100000)]
    public async Task Out_of_range_periods_are_clamped(int hours)
    {
        (await fx.Api.Viewer().GetAsync($"/api/reports/drivers?hours={hours}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reports_require_sign_in()
    {
        (await fx.Api.Anonymous().GetAsync("/api/reports/drivers")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
