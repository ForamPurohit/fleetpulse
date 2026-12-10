using FleetPulse.Api.Geo;
using FluentAssertions;
using Xunit;

namespace FleetPulse.Tests;

/// <summary>The simulator drives every demo, so its movement maths is worth pinning down.</summary>
public class SimulatorTests
{
    private static readonly (double Lat, double Lng) Start = (43.70, -79.40);
    private static readonly (double Lat, double Lng) East = (43.70, -79.30);    // ~8 km east
    private static readonly (double Lat, double Lng) North = (43.80, -79.40);   // ~11 km north

    [Fact]
    public void Starts_at_the_first_waypoint()
    {
        var v = new SimVehicle("T", 60, [Start, East]);
        (v.Lat, v.Lng).Should().Be(Start);
    }

    [Fact]
    public void Moves_the_expected_distance_for_its_speed()
    {
        var v = new SimVehicle("T", 60, [Start, East]);

        v.Advance(hours: 0.05);   // 60 km/h for 3 minutes = 3 km

        GeoMath.HaversineKm(Start.Lat, Start.Lng, v.Lat, v.Lng).Should().BeApproximately(3, 0.05);
        v.CurrentKph.Should().Be(60);
    }

    [Theory]
    [InlineData(true, 90.0)]    // heading east
    [InlineData(false, 0.0)]   // heading north
    public void Heading_points_along_the_route(bool east, double expected)
    {
        var v = new SimVehicle("T", 50, [Start, east ? East : North]);
        v.Advance(0.01);
        v.Heading.Should().BeApproximately(expected, 0.5);
    }

    [Fact]
    public void Carries_over_into_the_next_segment()
    {
        var corner = East;
        var v = new SimVehicle("T", 100, [Start, corner, (43.75, -79.30)]);   // east ~8 km, then north

        v.Advance(0.1);   // 10 km: past the corner by ~2 km

        v.Lng.Should().BeApproximately(-79.30, 1e-6);
        v.Lat.Should().BeGreaterThan(43.70);
        v.Heading.Should().BeApproximately(0, 0.5);
    }

    [Fact]
    public void Pauses_then_drives_back_at_the_end_of_the_route()
    {
        var v = new SimVehicle("T", 100, [Start, East]);

        v.Advance(1);   // far beyond the 8 km route
        v.CurrentKph.Should().Be(0, "the vehicle stops briefly at the end");
        (v.Lat, v.Lng).Should().Be(East);

        v.Advance(0.01);
        v.Heading.Should().BeApproximately(270, 0.5, "it returns westward");
        v.Lng.Should().BeLessThan(East.Lng);
    }

    [Fact]
    public void Parked_vehicles_do_not_move()
    {
        var parked = new SimVehicle("T", 0, [Start, East]);
        var singlePoint = new SimVehicle("T", 80, [Start]);

        parked.Advance(1);
        singlePoint.Advance(1);

        (parked.Lat, parked.Lng, parked.CurrentKph).Should().Be((Start.Lat, Start.Lng, 0d));
        (singlePoint.Lat, singlePoint.Lng, singlePoint.CurrentKph).Should().Be((Start.Lat, Start.Lng, 0d));
    }
}
