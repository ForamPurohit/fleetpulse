using System.Diagnostics;
using FleetPulse.Api.Data;
using FleetPulse.Api.Domain;
using FleetPulse.Api.Geo;
using FleetPulse.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace FleetPulse.Api.Telemetry;

/// <summary>
/// Drains the telemetry queue in small batches. For each batch it:
/// persists positions, updates live state in Redis, checks geofences, speeding and delivery ETAs,
/// writes alerts, and pushes everything to dispatchers over SignalR.
/// Batching keeps database round-trips low when hundreds of vehicles report every few seconds.
/// </summary>
public sealed class TelemetryProcessor(
    TelemetryQueue queue,
    IServiceScopeFactory scopes,
    LiveStateStore live,
    GeofenceCache geofences,
    IHubContext<FleetHub, IFleetClient> hub,
    TimeProvider clock,
    ILogger<TelemetryProcessor> log) : BackgroundService
{
    public const double SpeedLimitKph = 100;
    public const double ArrivalRadiusKm = 0.15;
    private const int MaxBatch = 500;

    private static readonly ActivitySource Tracing = new("FleetPulse.Telemetry");
    private static readonly GeometryFactory Geo = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var batch = new List<TelemetryPoint>(MaxBatch);
        while (await queue.Reader.WaitToReadAsync(ct))
        {
            batch.Clear();
            while (batch.Count < MaxBatch && queue.Reader.TryRead(out var p)) batch.Add(p);

            try { await ProcessBatchAsync(batch, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Failed to process telemetry batch of {Count}", batch.Count);
            }
        }
    }

    private async Task ProcessBatchAsync(List<TelemetryPoint> batch, CancellationToken ct)
    {
        using var activity = Tracing.StartActivity("process telemetry batch");
        activity?.SetTag("fleetpulse.batch_size", batch.Count);

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        var now = clock.GetUtcNow();

        var codes = batch.Select(p => p.VehicleCode).Distinct().ToList();
        var vehicles = await db.Vehicles.Where(v => codes.Contains(v.Code)).ToDictionaryAsync(v => v.Code, ct);
        var vehicleIds = vehicles.Values.Select(v => v.Id).ToList();
        var activeShipments = await db.Shipments
            .Where(s => s.VehicleId != null && vehicleIds.Contains(s.VehicleId.Value)
                        && (s.Status == ShipmentStatus.InTransit || s.Status == ShipmentStatus.Delayed))
            .ToListAsync(ct);
        var fences = await geofences.GetAsync(ct);

        var alerts = new List<(Alert Alert, string Code)>();
        var changedShipments = new List<Shipment>();

        // Only the latest ping per vehicle drives alerts and live state; every ping is still stored as history.
        foreach (var group in batch.GroupBy(p => p.VehicleCode))
        {
            if (!vehicles.TryGetValue(group.Key, out var vehicle))
            {
                log.LogWarning("Telemetry for unknown vehicle {Code} ignored", group.Key);
                continue;
            }

            foreach (var p in group)
                db.Positions.Add(new VehiclePosition
                {
                    VehicleId = vehicle.Id, Location = Geo.CreatePoint(new Coordinate(p.Lng, p.Lat)),
                    SpeedKph = p.SpeedKph, Heading = p.Heading, RecordedAt = p.RecordedAt,
                });

            var latest = group.MaxBy(p => p.RecordedAt)!;
            var point = Geo.CreatePoint(new Coordinate(latest.Lng, latest.Lat));

            if (latest.SpeedKph > SpeedLimitKph && vehicle.LastSpeedKph <= SpeedLimitKph)
                alerts.Add((NewAlert(vehicle, AlertType.Speeding, $"{vehicle.Code} is doing {latest.SpeedKph:0} km/h"), vehicle.Code));

            var (transitions, nowInside) = GeofenceEvaluator.Evaluate(point, fences, await live.GetInsideAsync(vehicle.Id));
            foreach (var t in transitions)
            {
                var type = t.Fence.Kind == nameof(GeofenceKind.Restricted) && t.Entered
                    ? AlertType.RestrictedZone
                    : t.Entered ? AlertType.GeofenceEnter : AlertType.GeofenceExit;
                var verb = t.Entered ? "entered" : "left";
                alerts.Add((NewAlert(vehicle, type, $"{vehicle.Code} {verb} {t.Fence.Name}"), vehicle.Code));
            }
            await live.SetInsideAsync(vehicle.Id, nowInside);

            foreach (var s in activeShipments.Where(s => s.VehicleId == vehicle.Id))
            {
                if (UpdateShipment(s, latest, now) is { } shipmentAlert)
                    alerts.Add((NewAlert(vehicle, shipmentAlert.Type, shipmentAlert.Message), vehicle.Code));
                changedShipments.Add(s);
            }

            vehicle.LastLocation = point;
            vehicle.LastSpeedKph = latest.SpeedKph;
            vehicle.LastSeenAt = latest.RecordedAt;
        }

        db.Alerts.AddRange(alerts.Select(a => a.Alert));
        await db.SaveChangesAsync(ct);

        var liveBatch = vehicles.Values.Where(v => v.LastLocation is not null)
            .Select(v => new VehicleLive(v.Id, v.Code, v.Name, v.DriverName,
                v.LastLocation!.Y, v.LastLocation.X, v.LastSpeedKph,
                batch.Last(p => p.VehicleCode == v.Code).Heading, v.LastSeenAt!.Value))
            .ToList();
        await live.SaveAsync(liveBatch);

        var dispatch = hub.Clients.Group(FleetHub.DispatchGroup);
        await dispatch.Positions(liveBatch);
        foreach (var (alert, code) in alerts)
            await dispatch.Alert(new AlertDto(alert.Id, alert.VehicleId, code, alert.Type.ToString(), alert.Message, alert.At));
        foreach (var s in changedShipments)
            await dispatch.Shipment(ShipmentMapping.ToDto(s));
    }

    /// <summary>Updates ETA / status; returns an alert when the shipment becomes late or is delivered.</summary>
    private static (AlertType Type, string Message)? UpdateShipment(Shipment s, TelemetryPoint at, DateTimeOffset now)
    {
        var destLat = s.Destination.Y;
        var destLng = s.Destination.X;

        if (GeoMath.HaversineKm(at.Lat, at.Lng, destLat, destLng) <= ArrivalRadiusKm)
        {
            s.Status = ShipmentStatus.Delivered;
            s.DeliveredAt = now;
            s.EstimatedArrival = now;
            return null;
        }

        var eta = EtaEstimator.Estimate(at.Lat, at.Lng, destLat, destLng, at.SpeedKph, now, s.PromisedBy);
        s.EstimatedArrival = eta.Eta;

        if (eta.IsLate && s.Status == ShipmentStatus.InTransit)
        {
            s.Status = ShipmentStatus.Delayed;
            var late = (eta.Eta - s.PromisedBy).TotalMinutes;
            return (AlertType.Delay, $"{s.TrackingCode} to {s.DestinationName} is running about {late:0} min late");
        }
        if (!eta.IsLate && s.Status == ShipmentStatus.Delayed)
            s.Status = ShipmentStatus.InTransit;

        return null;
    }

    private static Alert NewAlert(Vehicle v, AlertType type, string message) =>
        new() { VehicleId = v.Id, Type = type, Message = message };
}
