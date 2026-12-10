using FleetPulse.Api.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace FleetPulse.Api.Data;

/// <summary>Demo data around the Greater Toronto Area. Vehicle codes match the simulator.</summary>
public static class SeedData
{
    private static readonly GeometryFactory Geo = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static async Task SeedAsync(FleetDbContext db, TimeProvider clock)
    {
        if (await db.Vehicles.AnyAsync()) return;
        var now = clock.GetUtcNow();

        var vehicles = new[]
        {
            V("TRK-101", "Freightliner M2", "Priya Sharma"),
            V("TRK-102", "Isuzu NPR", "Marc Gagnon"),
            V("TRK-103", "Ford Transit", "Daniel Okafor"),
            V("TRK-104", "Hino 268", "Sophie Martin"),
            V("TRK-105", "Ram ProMaster", "Arjun Patel"),
            V("TRK-106", "Mercedes Sprinter", "Emily Chen"),
        };
        db.Vehicles.AddRange(vehicles);

        db.Geofences.AddRange(
            Fence("Mississauga depot", GeofenceKind.Depot, (43.6480, -79.7080), (43.6480, -79.6900), (43.6380, -79.6900), (43.6380, -79.7080)),
            Fence("Downtown customer zone", GeofenceKind.Customer, (43.6560, -79.3990), (43.6560, -79.3700), (43.6400, -79.3700), (43.6400, -79.3990)),
            Fence("Pearson airside (restricted)", GeofenceKind.Restricted, (43.6950, -79.6400), (43.6950, -79.6000), (43.6700, -79.6000), (43.6700, -79.6400)));

        db.Shipments.AddRange(
            S("FP7K2M9Q", "Union Market", "Union Station, Toronto", 43.6453, -79.3806, vehicles[0], now.AddMinutes(50)),
            S("FP3R8T1X", "Northgate Retail", "Vaughan Mills", 43.8255, -79.5385, vehicles[1], now.AddMinutes(70)),
            S("FP5W2N6B", "Eastview Clinics", "Scarborough Town Centre", 43.7757, -79.2578, vehicles[2], now.AddMinutes(8)), // will run late
            S("FP9D4H7C", "Square One Foods", "Square One, Mississauga", 43.5933, -79.6425, vehicles[3], now.AddMinutes(40)),
            S("FP2L6J8V", "Markham Tech Park", "Markham Centre", 43.8561, -79.3370, vehicles[4], now.AddMinutes(90)),
            S("FP8Q1Z4K", "Lakeshore Hardware", "Sherway Gardens", 43.6110, -79.5570, null, now.AddHours(3)));

        await db.SaveChangesAsync();
    }

    private static Vehicle V(string code, string name, string driver) =>
        new() { Id = Guid.NewGuid(), Code = code, Name = name, DriverName = driver };

    private static Geofence Fence(string name, GeofenceKind kind, params (double Lat, double Lng)[] pts)
    {
        var coords = pts.Select(p => new Coordinate(p.Lng, p.Lat)).Append(new Coordinate(pts[0].Lng, pts[0].Lat)).ToArray();
        return new Geofence { Id = Guid.NewGuid(), Name = name, Kind = kind, Area = Geo.CreatePolygon(coords) };
    }

    private static Shipment S(string code, string customer, string dest, double lat, double lng, Vehicle? v, DateTimeOffset promised) =>
        new()
        {
            Id = Guid.NewGuid(), TrackingCode = code, CustomerName = customer, DestinationName = dest,
            Destination = Geo.CreatePoint(new Coordinate(lng, lat)), VehicleId = v?.Id,
            Status = v is null ? ShipmentStatus.Scheduled : ShipmentStatus.InTransit, PromisedBy = promised,
        };
}
