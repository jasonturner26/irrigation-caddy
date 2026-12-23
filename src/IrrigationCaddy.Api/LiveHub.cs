using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Watering;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace IrrigationCaddy.Api;

[Authorize]
public sealed class LiveHub(WateringService watering) : Hub
{
    public const string SnapshotMessage = "snapshot";

    public override Task OnConnectedAsync() => Clients.Caller.SendAsync(SnapshotMessage, watering.Current);
}

internal sealed class HubPublisher(IHubContext<LiveHub> hub) : ISnapshotPublisher
{
    public Task PublishAsync(Snapshot snapshot, CancellationToken ct = default) =>
        hub.Clients.All.SendAsync(LiveHub.SnapshotMessage, snapshot, ct);
}
