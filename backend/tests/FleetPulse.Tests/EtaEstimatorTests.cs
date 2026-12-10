using FleetPulse.Api.Geo;
using FluentAssertions;
using Xunit;

namespace FleetPulse.Tests;

public class EtaEstimatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Haversine_matches_known_distance()
    {
        // Toronto Union Station to Ottawa Parliament Hill is roughly 352 km in a straight line.
        GeoMath.HaversineKm(43.6453, -79.3806, 45.4236, -75.7009).Should().BeApproximately(352, 5);
    }

    [Fact]
    public void Flags_late_delivery()
    {
        var eta = EtaEstimator.Estimate(43.6430, -79.6990, 43.7757, -79.2578, 60, Now, promisedBy: Now.AddMinutes(5));
        eta.IsLate.Should().BeTrue();
    }

    [Fact]
    public void Stopped_vehicle_uses_fallback_speed_instead_of_infinite_eta()
    {
        var eta = EtaEstimator.Estimate(43.6430, -79.6990, 43.6453, -79.3806, 0, Now, promisedBy: Now.AddHours(2));
        eta.Eta.Should().BeBefore(Now.AddHours(2));
        eta.IsLate.Should().BeFalse();
    }

    [Fact]
    public void Haversine_of_the_same_point_is_zero()
    {
        GeoMath.HaversineKm(43.65, -79.38, 43.65, -79.38).Should().Be(0);
    }

    [Fact]
    public void Remaining_distance_includes_the_road_factor()
    {
        var straight = GeoMath.HaversineKm(43.6430, -79.6990, 43.6453, -79.3806);
        var eta = EtaEstimator.Estimate(43.6430, -79.6990, 43.6453, -79.3806, 50, Now, Now.AddHours(5));
        eta.RemainingKm.Should().BeApproximately(straight * EtaEstimator.RoadFactor, 0.01);
    }

    [Fact]
    public void Live_speed_is_blended_with_city_speed()
    {
        // 13 km straight-line x 1.3 = ~16.9 km; blended speed (65 + 35) / 2 = 50 km/h -> ~20 minutes
        var eta = EtaEstimator.Estimate(43.70, -79.40, 43.70 + 13 / 111.2, -79.40, 65, Now, Now.AddHours(1));
        (eta.Eta - Now).TotalMinutes.Should().BeApproximately(20.3, 0.5);
    }

    [Fact]
    public void Arriving_exactly_on_the_promise_is_not_late()
    {
        var eta = EtaEstimator.Estimate(43.70, -79.40, 43.70, -79.40, 50, Now, promisedBy: Now);
        eta.IsLate.Should().BeFalse();
    }
}
