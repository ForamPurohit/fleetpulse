using NetTopologySuite.Geometries;

namespace FleetPulse.Api.Geo;

public sealed record GeofenceShape(Guid Id, string Name, string Kind, Polygon Area);

public sealed record GeofenceTransition(GeofenceShape Fence, bool Entered);

/// <summary>
/// Compares which fences a vehicle is in now with which it was in before, and reports entries and exits.
/// Pure and in-memory: geofences are few and cached, so per-ping checks never hit the database.
/// Lon/lat planar containment is accurate enough for city-scale fences.
/// </summary>
public static class GeofenceEvaluator
{
    public static (IReadOnlyList<GeofenceTransition> Transitions, IReadOnlySet<Guid> NowInside) Evaluate(
        Point position, IEnumerable<GeofenceShape> fences, IReadOnlySet<Guid> previouslyInside)
    {
        var nowInside = new HashSet<Guid>();
        var transitions = new List<GeofenceTransition>();

        foreach (var fence in fences)
        {
            var inside = fence.Area.Covers(position);
            if (inside) nowInside.Add(fence.Id);

            var wasInside = previouslyInside.Contains(fence.Id);
            if (inside && !wasInside) transitions.Add(new GeofenceTransition(fence, Entered: true));
            if (!inside && wasInside) transitions.Add(new GeofenceTransition(fence, Entered: false));
        }

        return (transitions, nowInside);
    }
}
