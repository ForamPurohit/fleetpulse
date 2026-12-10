using FleetPulse.Api.Telemetry;
using FleetPulse.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Realtime;

/// <summary>Real SignalR clients connected to the in-memory server, the same way the Angular console connects.</summary>
[Collection(FleetCollection.Name)]
public class FleetHubTests(FleetFixture fx)
{
    private HubConnection Connect(bool signedIn = true) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(fx.Api.Server.BaseAddress, "hubs/fleet"), o =>
            {
                o.HttpMessageHandlerFactory = _ => fx.Api.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;   // the test server has no real sockets
                if (signedIn)
                {
                    o.Headers["X-Test-User"] = "viewer";
                    o.Headers["X-Test-Roles"] = "fleet-viewer";
                }
            })
            .Build();

    [Fact]
    public async Task Signed_in_dispatcher_receives_live_positions()
    {
        await using var hub = Connect();
        var received = new TaskCompletionSource<VehicleLive>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<List<VehicleLive>>("Positions", batch =>
        {
            if (batch.FirstOrDefault(v => v.Code == "TRK-104" && v.SpeedKph == 33) is { } v) received.TrySetResult(v);
        });
        await hub.StartAsync();

        await fx.Api.Device().SendAsync(Ping("TRK-104", (43.6000, -79.6500), speed: 33, heading: 45));

        var vehicle = await received.Task.WaitAsync(TimeSpan.FromSeconds(15));
        vehicle.Lat.Should().BeApproximately(43.6, 1e-6);
        vehicle.Heading.Should().Be(45);
    }

    [Fact]
    public async Task Alerts_are_pushed_as_they_happen()
    {
        await using var hub = Connect();
        var alert = new TaskCompletionSource<AlertDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<AlertDto>("Alert", a => { if (a.VehicleCode == "TRK-104" && a.Type == "RestrictedZone") alert.TrySetResult(a); });
        await hub.StartAsync();

        await fx.Api.Device().SendAsync(Ping("TRK-104", Places.Open));
        await fx.Api.Device().SendAsync(Ping("TRK-104", Places.PearsonAirside, when: DateTimeOffset.UtcNow.AddMilliseconds(500)));

        (await alert.Task.WaitAsync(TimeSpan.FromSeconds(15))).Message.Should().Contain("Pearson airside");
    }

    [Fact]
    public async Task Shipment_updates_are_pushed()
    {
        await using var hub = Connect();
        var update = new TaskCompletionSource<ShipmentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<ShipmentDto>("Shipment", s => { if (s.TrackingCode == "FP2L6J8V") update.TrySetResult(s); });
        await hub.StartAsync();

        await fx.Api.Device().SendAsync(Ping("TRK-105", (43.84, -79.36)));   // heading to Markham Centre

        (await update.Task.WaitAsync(TimeSpan.FromSeconds(15))).EstimatedArrival.Should().NotBeNull();
    }

    [Fact]
    public async Task Anonymous_clients_cannot_connect()
    {
        await using var hub = Connect(signedIn: false);
        var act = () => hub.StartAsync();
        await act.Should().ThrowAsync<HttpRequestException>();
    }
}
