using System.Threading.Channels;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Alerts;

public sealed record Alert(AlertKind Kind, string Title, string Text);

/// <summary>Couldn't deliver an alert. The message is fit to show.</summary>
public sealed class DeliveryException(string message, Exception? inner = null) : Exception(message, inner);

public interface IAlertQueue
{
    void Add(Alert alert);
}

/// <summary>One way of reaching people.</summary>
public interface IAlertRoute
{
    string Name { get; }
    /// <summary>Whether this person has asked for it and it is set up.</summary>
    bool Reaches(User user, DeliverySettings delivery);
    Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default);
}

public interface ICheckIn
{
    Task CallAsync(string address, CancellationToken ct = default);
}

/// <summary>Sends alerts in the background, so that a slow mail server can't hold up any watering.</summary>
public sealed class AlertService(IServiceScopeFactory scopes, IEnumerable<IAlertRoute> routes, TimeProvider time, ILogger<AlertService> log) : BackgroundService, IAlertQueue
{
    private static readonly TimeSpan[] Retries = [TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(3)];
    private readonly Channel<Alert> _queue = Channel.CreateBounded<Alert>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Add(Alert alert) => _queue.Writer.TryWrite(alert);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var alert in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await SendAsync(alert, stoppingToken); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Sending an alert failed"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task SendAsync(Alert alert, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var delivery = (await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct)).Delivery;
        var users = await scope.ServiceProvider.GetRequiredService<IUserStore>().GetAllAsync(ct);
        await Task.WhenAll(users.Where(u => u.Alerts.Kinds.Contains(alert.Kind))
            .SelectMany(u => routes.Where(r => r.Reaches(u, delivery)).Select(r => DeliverAsync(r, u, alert, delivery, ct))));
    }

    private async Task DeliverAsync(IAlertRoute route, User user, Alert alert, DeliverySettings delivery, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { await route.SendAsync(user, alert, delivery, ct); return; }
            catch (DeliveryException e)
            {
                log.LogWarning("An alert didn't go out by {Route}: {Problem}", route.Name, e.Message);
                if (attempt == Retries.Length) return;
            }
            await Task.Delay(Retries[attempt], time, ct);
        }
    }

    /// <summary>Tries every route that reaches one person, and says how each went.</summary>
    public async Task<IReadOnlyList<TestResult>> TestAsync(User user, DeliverySettings delivery, CancellationToken ct)
    {
        var results = new List<TestResult>();
        foreach (var route in routes.Where(r => r.Reaches(user, delivery)))
        {
            string? problem = null;
            try { await route.SendAsync(user, new Alert(AlertKind.Problem, "Test from your garden", "Alerts will arrive like this one."), delivery, ct); }
            catch (DeliveryException e) { problem = e.Message; }
            results.Add(new TestResult(route.Name, problem));
        }
        return results;
    }
}

public sealed record TestResult(string Route, string? Problem);

/// <summary>Tells an outside service that the app is alive. That service raises the alarm when the calls stop.</summary>
public sealed class CheckInMonitor(IServiceScopeFactory scopes, ICheckIn checkIn, TimeProvider time, ILogger<CheckInMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                    if ((await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(stoppingToken)).Delivery.CheckInAddress is { } address)
                        await checkIn.CallAsync(address, stoppingToken);
            }
            catch (DeliveryException e) { log.LogWarning("The check-in failed: {Problem}", e.Message); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The check-in failed"); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), time, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
