using FleetPulse.Api.Reports;
using FluentAssertions;
using Xunit;

namespace FleetPulse.Tests;

public class DriverScoringTests
{
    private static DriverStatsRow Row(double speeding = 0, long alerts = 0, double idle = 0, double km = 50) =>
        new() { Code = "TRK-1", DriverName = "Test", DistanceKm = km, SpeedingMinutes = speeding, SafetyAlerts = alerts, IdleMinutes = idle };

    [Fact]
    public void Clean_shift_scores_100()
    {
        var card = DriverScoring.Score(Row());
        card.Score.Should().Be(100);
        card.Rating.Should().Be("Excellent");
        card.Notes.Should().Equal("No issues");
    }

    [Fact]
    public void Speeding_and_alerts_reduce_the_score_and_are_explained()
    {
        var card = DriverScoring.Score(Row(speeding: 5, alerts: 2));   // -10 speeding, -10 alerts
        card.Score.Should().Be(80);
        card.Notes.Should().Contain("5 min above 100 km/h").And.Contain("2 safety alerts");
    }

    [Fact]
    public void Idling_within_the_allowance_is_free()
    {
        DriverScoring.Score(Row(idle: IdleAllowanceMinutes())).Score.Should().Be(100);
        DriverScoring.Score(Row(idle: 90)).Score.Should().Be(90);   // 60 min excess / 6 = -10
    }

    [Fact]
    public void Score_never_goes_below_zero()
    {
        DriverScoring.Score(Row(speeding: 500, alerts: 50, idle: 1000)).Score.Should().BeInRange(0, 100);
    }

    private static double IdleAllowanceMinutes() => DriverScoring.IdleAllowanceMinutes;
}
