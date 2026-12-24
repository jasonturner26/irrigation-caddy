using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Watering;

/// <summary>Reads the controller for as long as the app runs.</summary>
public sealed class ControllerMonitor(WateringService watering, TimeProvider time, ILogger<ControllerMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = TimeSpan.FromSeconds(15);
            try { wait = await watering.PollAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError(e, "Reading the controller failed"); }
            try { await Task.Delay(wait, time, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
