using FleetPulse.Api.Data;
using FleetPulse.Api.Domain;
using FleetPulse.Api.Security;
using FleetPulse.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace FleetPulse.Api.Endpoints;

public sealed record CreateGeofenceRequest(string Name, GeofenceKind Kind, double[][] Coordinates);
public sealed record AssignShipmentRequest(Guid VehicleId);

public static class FleetEndpoints
{
    private static readonly GeometryFactory Geo = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static void MapFleetApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---- Device ingestion (API key, not user auth) ----
        api.MapPost("/telemetry", (TelemetryPoint[] points, TelemetryQueue queue) =>
        {
            if (points.Length is 0 or > 1000)
                return Results.Problem("Send between 1 and 1000 points per request.", statusCode: 400);

            foreach (var p in points)
                if (!p.IsValid(out var error))
                    return Results.Problem($"{p.VehicleCode}: {error}", statusCode: 400);

            foreach (var p in points)
                if (!queue.TryEnqueue(p))
                    return Results.Problem("Ingestion is at capacity. Retry after a short delay.", statusCode: 503);

            return Results.Accepted();
        })
        .AddEndpointFilter<DeviceKeyFilter>()
        .WithTags("Telemetry");

        // ---- Dispatcher API ----
        var fleet = api.MapGroup("").RequireAuthorization(Policies.CanView).WithTags("Fleet");

        fleet.MapGet("/vehicles/live", async (LiveStateStore live) => Results.Ok(await live.GetAllAsync()));

        fleet.MapGet("/vehicles/{id:guid}/trail", async (Guid id, FleetDbContext db, TimeProvider clock, int minutes = 30) =>
        {
            var since = clock.GetUtcNow().AddMinutes(-Math.Clamp(minutes, 1, 24 * 60));
            var trail = await db.Positions.AsNoTracking()
                .Where(p => p.VehicleId == id && p.RecordedAt >= since)
                .OrderBy(p => p.RecordedAt)
                .Select(p => new { p.Location, p.SpeedKph, p.Heading, p.RecordedAt })
                .ToListAsync();
            // Coordinates are read in memory: ST_X/ST_Y work on geometry, while this column is geography.
            return Results.Ok(trail.Select(p => new { lat = p.Location.Y, lng = p.Location.X, p.SpeedKph, p.Heading, p.RecordedAt }));
        });

        // PostGIS: ST_Distance on geography returns metres and uses the GiST index for ordering.
        fleet.MapGet("/vehicles/nearest", async (double lat, double lng, FleetDbContext db, int take = 3) =>
        {
            var here = Geo.CreatePoint(new Coordinate(lng, lat));
            var nearest = await db.Vehicles.AsNoTracking()
                .Where(v => v.LastLocation != null)
                .OrderBy(v => v.LastLocation!.Distance(here))
                .Take(Math.Clamp(take, 1, 20))
                .Select(v => new { v.Id, v.Code, v.Name, v.DriverName, distanceKm = v.LastLocation!.Distance(here) / 1000 })
                .ToListAsync();
            return Results.Ok(nearest);
        });

        fleet.MapGet("/geofences", async (FleetDbContext db) =>
        {
            var fences = await db.Geofences.AsNoTracking().ToListAsync();
            return Results.Ok(fences.Select(f => new
            {
                f.Id, f.Name, Kind = f.Kind.ToString(),
                Coordinates = f.Area.ExteriorRing.Coordinates.Select(c => new[] { c.Y, c.X }), // [lat, lng] for Leaflet
            }));
        });

        fleet.MapPost("/geofences", async (CreateGeofenceRequest req, FleetDbContext db, GeofenceCache cache) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name) || req.Coordinates is not { Length: >= 3 })
                return Results.Problem("A geofence needs a name and at least three [lat, lng] points.", statusCode: 400);

            if (req.Coordinates.Length > 200 || req.Coordinates.Any(c => c is not { Length: 2 } || c[0] is < -90 or > 90 || c[1] is < -180 or > 180))
                return Results.Problem("Each point must be [lat, lng], with at most 200 points.", statusCode: 400);

            var coords = req.Coordinates.Select(c => new Coordinate(c[1], c[0])).ToList();
            if (!coords[0].Equals2D(coords[^1])) coords.Add(coords[0]);   // close the ring

            var polygon = Geo.CreatePolygon(coords.ToArray());
            if (!polygon.IsValid) return Results.Problem("The geofence outline crosses itself.", statusCode: 400);

            var fence = new Geofence { Id = Guid.NewGuid(), Name = req.Name.Trim(), Kind = req.Kind, Area = polygon };
            db.Geofences.Add(fence);
            await db.SaveChangesAsync();
            cache.Invalidate();
            return Results.Created($"/api/geofences/{fence.Id}", new { fence.Id });
        }).RequireAuthorization(Policies.CanDispatch);

        fleet.MapDelete("/geofences/{id:guid}", async (Guid id, FleetDbContext db, GeofenceCache cache) =>
        {
            var deleted = await db.Geofences.Where(g => g.Id == id).ExecuteDeleteAsync();
            if (deleted == 0) return Results.NotFound();
            cache.Invalidate();
            return Results.NoContent();
        }).RequireAuthorization(Policies.CanDispatch);

        fleet.MapGet("/alerts", async (FleetDbContext db, int take = 50) =>
        {
            var alerts = await db.Alerts.AsNoTracking()
                .OrderByDescending(a => a.At).Take(Math.Clamp(take, 1, 200))
                .Join(db.Vehicles, a => a.VehicleId, v => v.Id,
                      (a, v) => new AlertDto(a.Id, a.VehicleId, v.Code, a.Type.ToString(), a.Message, a.At))
                .ToListAsync();
            return Results.Ok(alerts);
        });

        fleet.MapGet("/shipments", async (FleetDbContext db) =>
        {
            var list = await db.Shipments.AsNoTracking().OrderBy(s => s.PromisedBy).ToListAsync();
            return Results.Ok(list.Select(ShipmentMapping.ToDto));
        });

        fleet.MapPost("/shipments/{id:guid}/assign", async (Guid id, AssignShipmentRequest req, FleetDbContext db) =>
        {
            var s = await db.Shipments.FindAsync(id);
            if (s is null) return Results.NotFound();
            if (s.Status == ShipmentStatus.Delivered) return Results.Conflict(new { error = "This shipment was already delivered." });
            if (!await db.Vehicles.AnyAsync(v => v.Id == req.VehicleId)) return Results.NotFound(new { error = "Vehicle not found." });

            s.VehicleId = req.VehicleId;
            s.Status = ShipmentStatus.InTransit;
            await db.SaveChangesAsync();
            return Results.Ok(ShipmentMapping.ToDto(s));
        }).RequireAuthorization(Policies.CanDispatch);

        // ---- Public customer tracking (no login, rate limited, coarse location only) ----
        api.MapGet("/track/{code}", async (string code, FleetDbContext db) =>
        {
            var s = await db.Shipments.AsNoTracking().FirstOrDefaultAsync(x => x.TrackingCode == code.ToUpper());
            if (s is null) return Results.NotFound(new { error = "No shipment found with that tracking code." });

            object? approx = null;
            if (s.Status is ShipmentStatus.InTransit or ShipmentStatus.Delayed && s.VehicleId is { } vid)
            {
                var v = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vid);
                // Rounded to ~1 km so the public page never exposes a driver's exact position.
                if (v?.LastLocation is { } loc)
                    approx = new { lat = Math.Round(loc.Y, 2), lng = Math.Round(loc.X, 2) };
            }

            return Results.Ok(new
            {
                s.TrackingCode, s.CustomerName, s.DestinationName, Status = s.Status.ToString(),
                s.PromisedBy, s.EstimatedArrival, s.DeliveredAt, ApproximateLocation = approx,
            });
        })
        .RequireRateLimiting("public")
        .WithTags("Public");
    }
}
