using System.Net;
using System.Net.Http.Json;
using FleetPulse.Api.Telemetry;
using FleetPulse.IntegrationTests.Infrastructure;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

/// <summary>Nearest-vehicle search, assignment, delivery completion and late-delivery detection.</summary>
[Collection(FleetCollection.Name)]
public class DispatchTests(FleetFixture fx)
{
    private sealed record Nearby(Guid Id, string Code, double DistanceKm);

    private Task<List<ShipmentDto>> Shipments() => fx.Api.Dispatcher().GetAsync<List<ShipmentDto>>("/api/shipments");
    private async Task<Guid> VehicleId(string code) =>
        (await fx.Api.Dispatcher().GetAsync<List<VehicleLive>>("/api/vehicles/live")).Single(v => v.Code == code).Id;

    private async Task DriveAll(params (string Code, (double, double) At, double Speed)[] moves)
    {
        var when = DateTimeOffset.UtcNow;
        await fx.Api.Device().SendAsync(moves.Select(m => Ping(m.Code, m.At, m.Speed, when: when)).ToArray());
        foreach (var m in moves) await fx.Api.Dispatcher().WaitForLiveAsync(m.Code, when);
    }

    [Fact]
    public async Task Nearest_vehicles_are_ranked_by_real_distance()
    {
        await DriveAll(
            ("TRK-101", (43.8000, -79.6000), 0),
            ("TRK-102", (43.8100, -79.6000), 0),    // ~1.1 km north
            ("TRK-103", (43.8200, -79.6000), 0));   // ~2.2 km north

        var nearest = await fx.Api.Dispatcher().GetAsync<List<Nearby>>("/api/vehicles/nearest?lat=43.8&lng=-79.6&take=3");

        nearest.Select(n => n.Code).Should().Equal("TRK-101", "TRK-102", "TRK-103");
        nearest[0].DistanceKm.Should().BeLessThan(0.01);
        nearest[1].DistanceKm.Should().BeApproximately(1.11, 0.05);
        nearest[2].DistanceKm.Should().BeApproximately(2.22, 0.05);
    }

    [Fact]
    public async Task Nearest_respects_take_limits()
    {
        await DriveAll(("TRK-101", Places.Open, 10));
        (await fx.Api.Viewer().GetAsync<List<Nearby>>("/api/vehicles/nearest?lat=43.75&lng=-79.45&take=1")).Should().ContainSingle();
    }

    [Fact]
    public async Task Dispatcher_assigns_a_scheduled_delivery()
    {
        await DriveAll(("TRK-106", Places.Depot, 0));
        var shipment = (await Shipments()).Single(s => s.TrackingCode == "FP8Q1Z4K");
        var vehicleId = await VehicleId("TRK-106");

        var response = await fx.Api.Dispatcher().PostAsJsonAsync($"/api/shipments/{shipment.Id}/assign", new { vehicleId }, Json);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await response.ReadAsync<ShipmentDto>();
        updated.Status.Should().Be("InTransit");
        updated.VehicleId.Should().Be(vehicleId);
    }

    [Fact]
    public async Task Assignment_validates_ids_and_role()
    {
        var shipment = (await Shipments()).First(s => s.Status != "Delivered");
        await DriveAll(("TRK-101", Places.Open, 10));
        var vehicleId = await VehicleId("TRK-101");

        (await fx.Api.Dispatcher().PostAsJsonAsync($"/api/shipments/{Guid.NewGuid()}/assign", new { vehicleId }, Json))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.Api.Dispatcher().PostAsJsonAsync($"/api/shipments/{shipment.Id}/assign", new { vehicleId = Guid.NewGuid() }, Json))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.Api.Viewer().PostAsJsonAsync($"/api/shipments/{shipment.Id}/assign", new { vehicleId }, Json))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Arriving_at_the_destination_completes_the_delivery()
    {
        // TRK-104 carries FP9D4H7C to Square One, Mississauga.
        await DriveAll(("TRK-104", (43.5933, -79.6425), 5));

        var shipment = (await Shipments()).Single(s => s.TrackingCode == "FP9D4H7C");
        shipment.Status.Should().Be("Delivered");
        shipment.DeliveredAt.Should().NotBeNull();

        var vehicleId = await VehicleId("TRK-104");
        (await fx.Api.Dispatcher().PostAsJsonAsync($"/api/shipments/{shipment.Id}/assign", new { vehicleId }, Json))
            .StatusCode.Should().Be(HttpStatusCode.Conflict, "a delivered shipment cannot be reassigned");
    }

    [Fact]
    public async Task Delivery_that_cannot_make_its_promise_is_flagged_late()
    {
        // FP5W2N6B (TRK-103, Scarborough) was promised 8 minutes after start-up; the depot is ~40 km away.
        await DriveAll(("TRK-103", Places.Depot, 30));

        var shipment = (await Shipments()).Single(s => s.TrackingCode == "FP5W2N6B");
        shipment.Status.Should().Be("Delayed");
        shipment.EstimatedArrival.Should().BeAfter(shipment.PromisedBy);
        (await fx.Api.Dispatcher().AlertsAsync("TRK-103")).Should().Contain(a => a.Type == "Delay" && a.Message.StartsWith("FP5W2N6B"));
    }

    [Fact]
    public async Task On_time_delivery_gets_an_eta_before_its_promise()
    {
        // FP3R8T1X (TRK-102, Vaughan Mills) was promised 70 minutes out; start about 3 km away.
        await DriveAll(("TRK-102", (43.80, -79.52), 50));

        var shipment = (await Shipments()).Single(s => s.TrackingCode == "FP3R8T1X");
        shipment.Status.Should().Be("InTransit");
        shipment.EstimatedArrival.Should().NotBeNull().And.BeBefore(shipment.PromisedBy);
    }
}
