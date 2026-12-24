using System.Globalization;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Reports;

/// <summary>Tells those who asked for it, on the first morning of a month, how much the last month took.</summary>
public sealed class MonthlySummary(IServiceScopeFactory scopes, IAlertQueue alerts, TimeProvider time)
{
    private const int Hour = 8;

    public async Task TickAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISettingsStore>();
        var settings = await store.GetAsync(ct);
        var local = TimeZoneInfo.ConvertTimeFromUtc(time.GetUtcNow().UtcDateTime, TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone));
        var month = new DateOnly(local.Year, local.Month, 1);
        if (settings.SummarizedUpTo == month || (settings.SummarizedUpTo is not null && local.Day == 1 && local.Hour < Hour)) return;
        await store.UpdateAsync(s => s.SummarizedUpTo = month, ct);
        if (settings.SummarizedUpTo is null) return; // the app is new, so there is no full month to tell about

        var last = month.AddMonths(-1);
        var report = await scope.ServiceProvider.GetRequiredService<ReportService>().GetAsync(last, month.AddDays(-1), ct);
        if (report.Total.Minutes == 0 && report.Saved.ProgramRuns == 0) return;
        var words = new Words(settings);
        var text = $"{words.Minutes(report.Total.Minutes)} of watering";
        if (report.Total.Litres is { } litres) text += $", {words.Volume(litres)}";
        if (report.Total.Cost is { } cost) text += $", about {cost.ToString("0.00", CultureInfo.InvariantCulture)} {settings.Currency}".TrimEnd();
        text += ".";
        if (report.Saved.ProgramRuns > 0) text += $" Holding back for the weather saved {words.Minutes(report.Saved.Minutes)}.";
        alerts.Add(new Alert(AlertKind.MonthlySummary, $"Your garden in {last.ToString("MMMM", CultureInfo.InvariantCulture)}", text));
    }
}

public sealed class SummaryMonitor(MonthlySummary summary, TimeProvider time, ILogger<SummaryMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await summary.TickAsync(stoppingToken); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The monthly summary failed"); }
            try { await Task.Delay(TimeSpan.FromMinutes(20), time, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
