using NetTopologySuite.Geometries;

namespace FleetPulse.Api.Domain;

public enum GeofenceKind { Depot, Customer, Restricted }
public enum ShipmentStatus { Scheduled, InTransit, Delayed, Delivered }
public enum AlertType { GeofenceEnter, GeofenceExit, RestrictedZone, Speeding, Delay }

public class Vehicle
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";          // e.g. TRK-101, what devices report
    public string Name { get; set; } = "";
    public string DriverName { get; set; } = "";
    public Point? LastLocation { get; set; }        // geography(Point, 4326): distances in metres
    public double LastSpeedKph { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}

public class VehiclePosition
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public Point Location { get; set; } = null!;
    public double SpeedKph { get; set; }
    public double Heading { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

public class Geofence
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public GeofenceKind Kind { get; set; }
    public Polygon Area { get; set; } = null!;      // geometry(Polygon, 4326)
}

public class Shipment
{
    public Guid Id { get; set; }
    public string TrackingCode { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string DestinationName { get; set; } = "";
    public Point Destination { get; set; } = null!;
    public Guid? VehicleId { get; set; }
    public ShipmentStatus Status { get; set; } = ShipmentStatus.Scheduled;
    public DateTimeOffset PromisedBy { get; set; }
    public DateTimeOffset? EstimatedArrival { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}

public class Alert
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public AlertType Type { get; set; }
    public string Message { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}
