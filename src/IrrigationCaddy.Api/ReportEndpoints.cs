using System.Text;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Reports;

namespace IrrigationCaddy.Api;

public sealed record PriceEdit(double? WaterPrice, string? Currency);

public static class ReportEndpoints
{
    public static void MapReports(this RouteGroupBuilder api)
    {
        api.MapGet("/reports", (DateOnly from, DateOnly to, ReportService reports, CancellationToken ct) =>
        {
            Check(from, to);
            return reports.GetAsync(from, to, ct);
        }).ForKeys(KeyPower.Read);
        api.MapGet("/reports/runs.csv", async (DateOnly from, DateOnly to, ReportService reports, CancellationToken ct) =>
        {
            Check(from, to);
            return Csv(await reports.RunsAsCsvAsync(from, to, ct), $"watering {from:yyyy-MM-dd} to {to:yyyy-MM-dd}.csv");
        });
        api.MapGet("/reports/days.csv", async (DateOnly from, DateOnly to, ReportService reports, CancellationToken ct) =>
        {
            Check(from, to);
            return Csv(await reports.DaysAsCsvAsync(from, to, ct), $"days {from:yyyy-MM-dd} to {to:yyyy-MM-dd}.csv");
        });

        api.MapPut("/water-price", async (PriceEdit edit, ISettingsStore settings) =>
        {
            if (edit.WaterPrice is < 0 or > 100_000) throw new InvalidInputException("That price isn't sensible.");
            var currency = edit.Currency?.Trim().ToUpperInvariant();
            if (edit.WaterPrice is not null && (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))) throw new InvalidInputException("Give the currency as three letters, such as EUR.");
            await settings.UpdateAsync(s => (s.WaterPrice, s.Currency) = (edit.WaterPrice, edit.WaterPrice is null ? null : currency));
            return Results.NoContent();
        });
    }

    public static void Check(DateOnly from, DateOnly to)
    {
        if (from.Year < 2000 || to < from || to.DayNumber - from.DayNumber >= ReportService.MaxDays) throw new InvalidInputException($"Choose up to {ReportService.MaxDays} days.");
    }

    /// <summary>The mark at the start makes Excel read the accents right.</summary>
    private static IResult Csv(string text, string name) => Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(), "text/csv", name);
}
