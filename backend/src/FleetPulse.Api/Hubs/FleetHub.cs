using FleetPulse.Api.Security;
using FleetPulse.Api.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FleetPulse.Api.Hubs;

/// <summary>Strongly typed client contract: the server can only call these methods on browsers.</summary>
public interface IFleetClient
{
    Task Positions(IReadOnlyList<VehicleLive> vehicles);
    Task Alert(AlertDto alert);
    Task Shipment(ShipmentDto shipment);
}

[Authorize(Policy = Policies.CanView)]
public sealed class FleetHub : Hub<IFleetClient>
{
    public const string DispatchGroup = "dispatch";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, DispatchGroup);
        await base.OnConnectedAsync();
    }
}
