using FleetPulse.Api.Domain;

namespace FleetPulse.Api.Telemetry;

public static class ShipmentMapping
{
    public static ShipmentDto ToDto(Shipment s) => new(
        s.Id, s.TrackingCode, s.CustomerName, s.DestinationName,
        s.Destination.Y, s.Destination.X, s.VehicleId, s.Status.ToString(),
        s.PromisedBy, s.EstimatedArrival, s.DeliveredAt);
}
