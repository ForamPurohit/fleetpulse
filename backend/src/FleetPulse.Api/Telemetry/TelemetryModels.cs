namespace FleetPulse.Api.Telemetry;

/// <summary>One GPS ping as sent by a vehicle device.</summary>
public sealed record TelemetryPoint(string VehicleCode, double Lat, double Lng, double SpeedKph, double Heading, DateTimeOffset RecordedAt)
{
    public bool IsValid(out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(VehicleCode)) error = "vehicleCode is required.";
        else if (Lat is < -90 or > 90) error = "lat must be between -90 and 90.";
        else if (Lng is < -180 or > 180) error = "lng must be between -180 and 180.";
        else if (SpeedKph is < 0 or > 250) error = "speedKph must be between 0 and 250.";
        else if (RecordedAt > DateTimeOffset.UtcNow.AddMinutes(5)) error = "recordedAt is in the future.";
        return error is null;
    }
}

/// <summary>What dashboards receive over SignalR and REST.</summary>
public sealed record VehicleLive(
    Guid Id, string Code, string Name, string DriverName,
    double Lat, double Lng, double SpeedKph, double Heading, DateTimeOffset At);

public sealed record AlertDto(long Id, Guid VehicleId, string VehicleCode, string Type, string Message, DateTimeOffset At);

public sealed record ShipmentDto(
    Guid Id, string TrackingCode, string CustomerName, string DestinationName,
    double DestLat, double DestLng, Guid? VehicleId, string Status,
    DateTimeOffset PromisedBy, DateTimeOffset? EstimatedArrival, DateTimeOffset? DeliveredAt);
