using System.Collections.Concurrent;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Tests;

/// <summary>Keeps the alerts that would have gone out.</summary>
public sealed class FakeRoute : IAlertRoute
{
    public ConcurrentQueue<(string User, Alert Alert)> Sent { get; } = [];
    public string Name => "fake";
    public bool Reaches(User user, DeliverySettings delivery) => true;

    public Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default)
    {
        Sent.Enqueue((user.Name, alert));
        return Task.CompletedTask;
    }

    /// <summary>Alerts go out in the background, so this waits for one.</summary>
    public async Task<Alert> WaitForAsync(AlertKind kind)
    {
        for (var i = 0; i < 200; i++)
        {
            if (Sent.Select(s => s.Alert).FirstOrDefault(a => a.Kind == kind) is { } found) return found;
            await Task.Delay(20);
        }
        throw new TimeoutException($"No alert of the kind {kind}");
    }
}
