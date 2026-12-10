using FleetPulse.Api.Geo;
using FluentAssertions;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using Xunit;

namespace FleetPulse.Tests;

public class GeofenceEvaluatorTests
{
    private static readonly GeometryFactory Geo = NtsGeometryServices.Instance.CreateGeometryFactory(4326);

    // A small square around downtown Toronto.
    private static readonly GeofenceShape Downtown = new(Guid.NewGuid(), "Downtown", "Customer",
        Geo.CreatePolygon([new(-79.40, 43.64), new(-79.37, 43.64), new(-79.37, 43.66), new(-79.40, 43.66), new(-79.40, 43.64)]));

    private static Point At(double lat, double lng) => Geo.CreatePoint(new Coordinate(lng, lat));

    [Fact]
    public void Reports_entry_when_vehicle_moves_inside()
    {
        var (transitions, inside) = GeofenceEvaluator.Evaluate(At(43.65, -79.38), [Downtown], new HashSet<Guid>());

        transitions.Should().ContainSingle().Which.Entered.Should().BeTrue();
        inside.Should().Contain(Downtown.Id);
    }

    [Fact]
    public void Reports_exit_when_vehicle_leaves()
    {
        var (transitions, inside) = GeofenceEvaluator.Evaluate(At(43.70, -79.38), [Downtown], new HashSet<Guid> { Downtown.Id });

        transitions.Should().ContainSingle().Which.Entered.Should().BeFalse();
        inside.Should().BeEmpty();
    }

    [Fact]
    public void Stays_quiet_while_vehicle_remains_inside()
    {
        var (transitions, _) = GeofenceEvaluator.Evaluate(At(43.65, -79.38), [Downtown], new HashSet<Guid> { Downtown.Id });
        transitions.Should().BeEmpty();
    }

    [Fact]
    public void Point_on_the_boundary_counts_as_inside()
    {
        var (_, inside) = GeofenceEvaluator.Evaluate(At(43.64, -79.385), [Downtown], new HashSet<Guid>());
        inside.Should().Contain(Downtown.Id);
    }

    [Fact]
    public void Handles_several_fences_at_once()
    {
        var overlapping = new GeofenceShape(Guid.NewGuid(), "Core", "Restricted",
            Geo.CreatePolygon([new(-79.39, 43.645), new(-79.38, 43.645), new(-79.38, 43.655), new(-79.39, 43.655), new(-79.39, 43.645)]));
        var far = new GeofenceShape(Guid.NewGuid(), "Far", "Depot",
            Geo.CreatePolygon([new(-80, 44), new(-79.9, 44), new(-79.9, 44.1), new(-80, 44.1), new(-80, 44)]));

        var (transitions, inside) = GeofenceEvaluator.Evaluate(At(43.65, -79.385), [Downtown, overlapping, far], new HashSet<Guid> { far.Id });

        inside.Should().BeEquivalentTo(new[] { Downtown.Id, overlapping.Id });
        transitions.Should().HaveCount(3);
        transitions.Single(t => t.Fence.Id == far.Id).Entered.Should().BeFalse();
    }

    [Fact]
    public void No_fences_means_no_transitions()
    {
        var (transitions, inside) = GeofenceEvaluator.Evaluate(At(43.65, -79.38), [], new HashSet<Guid>());
        transitions.Should().BeEmpty();
        inside.Should().BeEmpty();
    }
}
