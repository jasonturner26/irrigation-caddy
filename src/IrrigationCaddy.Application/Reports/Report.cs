using System.Globalization;
using System.Text;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Reports;

public sealed record ReportDay(DateOnly Date, IReadOnlyList<ZoneMinutes> Zones, double? Rain, double? Wind, double? Low, double? High);

/// <param name="Litres">Null if the zone's flow isn't known.</param>
/// <param name="DepthIsTypical">True if the depth goes by what is usual for the zone's type.</param>
public sealed record ZoneTotal(int Zone, int Runs, double Minutes, double? Litres, double Millimetres, bool DepthIsTypical);

/// <param name="Litres">Of the zones whose flow is known.</param>
/// <param name="ZonesWithoutFlow">Zones that watered and are missing from the litres and the cost.</param>
public sealed record Totals(double Minutes, double? Litres, double? Cost, int ZonesWithoutFlow);

/// <param name="Minutes">Watering that programs left out for wind, rain or frost.</param>
public sealed record WeatherSavings(int ProgramRuns, double Minutes, double? Litres);

/// <param name="Before">The same number of days just before, or null if nothing was recorded then.</param>
public sealed record Report(DateOnly From, DateOnly To, IReadOnlyList<ReportDay> Days, IReadOnlyList<ZoneTotal> Zones, Totals Total, Totals? Before, WeatherSavings Saved);

public sealed class ReportService(IRunStore runs, IProgramRunStore programRuns, IZoneStore zoneStore, ISettingsStore settingsStore, IDailyWeatherStore weather, TimeProvider time)
{
    public const int MaxDays = 400;

    private DateTime NowUtc => time.GetUtcNow().UtcDateTime;

    private sealed record Data(AppSettings Settings, TimeZoneInfo TimeZone, IReadOnlyDictionary<int, Zone> Zones, DateTime NowUtc)
    {
        public DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZone));
        public double Minutes(WateringRun run) => ((run.EndedAtUtc ?? NowUtc) - run.StartedAtUtc).TotalMinutes;
        public double? Litres(int zone, double minutes) => Zones.GetValueOrDefault(zone)?.LitresPerMinute * minutes;
    }

    private async Task<Data> LoadAsync(CancellationToken ct)
    {
        var settings = await settingsStore.GetAsync(ct);
        return new Data(settings, TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone), (await zoneStore.GetAllAsync(ct)).ToDictionary(z => z.Number), NowUtc);
    }

    /// <summary>Everything that started on these days, with a day of slack that callers must filter by <see cref="Data.Day"/>.</summary>
    private static DateTime Slack(DateOnly day) => day.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public async Task<DateOnly> TodayAsync(CancellationToken ct) => (await LoadAsync(ct)).Day(NowUtc);

    public async Task<Report> GetAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var data = await LoadAsync(ct);
        var length = to.DayNumber - from.DayNumber + 1;
        var beforeFrom = from.AddDays(-length);
        var all = (await runs.GetSinceAsync(Slack(beforeFrom), ct)).ToLookup(r => data.Day(r.StartedAtUtc));
        List<WateringRun> Between(DateOnly first, DateOnly last) => [.. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).SelectMany(i => all[first.AddDays(i)])];
        var now = Between(from, to);
        var before = Between(beforeFrom, from.AddDays(-1));
        var sky = (await weather.GetAsync(from, to, ct)).ToDictionary(w => w.Date);

        return new Report(from, to,
            [
                .. Enumerable.Range(0, length).Select(from.AddDays).Select(day => new ReportDay(day,
                    [.. all[day].GroupBy(r => r.ZoneNumber).OrderBy(g => g.Key).Select(g => new ZoneMinutes(g.Key, Math.Round(g.Sum(data.Minutes), 1)))],
                    sky.GetValueOrDefault(day)?.Rain, sky.GetValueOrDefault(day)?.Wind, sky.GetValueOrDefault(day)?.Low, sky.GetValueOrDefault(day)?.High)),
            ],
            [
                .. now.GroupBy(r => r.ZoneNumber).OrderBy(g => g.Key).Select(g =>
                {
                    var minutes = g.Sum(data.Minutes);
                    var zone = data.Zones.GetValueOrDefault(g.Key);
                    return new ZoneTotal(g.Key, g.Count(), Math.Round(minutes, 1), data.Litres(g.Key, minutes), Math.Round((zone?.RateOrTypical ?? 0) * minutes / 60, 1), zone?.MillimetresPerHour is null);
                }),
            ],
            Total(now, data), before.Count == 0 ? null : Total(before, data), await SavingsAsync(from, to, data, ct));
    }

    private static Totals Total(List<WateringRun> list, Data data)
    {
        var byZone = list.GroupBy(r => r.ZoneNumber).Select(g => (Zone: g.Key, Minutes: g.Sum(data.Minutes))).ToList();
        var litres = byZone.Select(z => data.Litres(z.Zone, z.Minutes)).ToList();
        double? sum = litres.Any(l => l is not null) ? litres.Sum(l => l ?? 0) : null;
        return new Totals(Math.Round(byZone.Sum(z => z.Minutes), 1), sum, sum / 1000 * data.Settings.WaterPrice, litres.Count(l => l is null));
    }

    private async Task<WeatherSavings> SavingsAsync(DateOnly from, DateOnly to, Data data, CancellationToken ct)
    {
        var held = (await programRuns.GetPlannedAfterAsync(Slack(from), ct))
            .Where(r => data.Day(r.PlannedAtUtc) is var day && day >= from && day <= to && r.Zones.Any(z => z.SavedMinutes > 0)).ToList();
        var zones = held.SelectMany(r => r.Zones).Where(z => z.SavedMinutes > 0).ToList();
        var litres = zones.Select(z => data.Litres(z.Zone, z.SavedMinutes)).Where(l => l is not null).ToList();
        return new WeatherSavings(held.Count, Math.Round(zones.Sum(z => z.SavedMinutes), 1), litres.Count == 0 ? null : litres.Sum());
    }

    // ---- For a spreadsheet

    public async Task<string> RunsAsCsvAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var data = await LoadAsync(ct);
        var csv = new StringBuilder("Date,Start,Zone,Name,Minutes,Litres,Started by,Result\r\n");
        foreach (var run in (await runs.GetSinceAsync(Slack(from), ct)).Where(r => data.Day(r.StartedAtUtc) is var day && day >= from && day <= to))
        {
            var minutes = data.Minutes(run);
            var by = run.Source switch
            {
                RunSource.App => run.StartedBy,
                RunSource.Program => run.ProgramName,
                RunSource.ControllerProgram => $"Controller program {run.ProgramNumber}",
                _ => "Elsewhere",
            };
            var start = TimeZoneInfo.ConvertTimeFromUtc(run.StartedAtUtc, data.TimeZone);
            Row(csv, start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start.ToString("HH:mm", CultureInfo.InvariantCulture), run.ZoneNumber,
                data.Zones.GetValueOrDefault(run.ZoneNumber)?.Name, Math.Round(minutes, 1), Rounded(data.Litres(run.ZoneNumber, minutes)), by, run.Outcome);
        }
        return csv.ToString();
    }

    public async Task<string> DaysAsCsvAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var data = await LoadAsync(ct);
        var csv = new StringBuilder("Date,Minutes,Litres,Rain mm,Strongest wind km/h,Low °C,High °C\r\n");
        foreach (var day in (await GetAsync(from, to, ct)).Days)
        {
            var litres = day.Zones.Select(z => data.Litres(z.Zone, z.Minutes)).Where(l => l is not null).ToList();
            Row(csv, day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), day.Zones.Sum(z => z.Minutes), litres.Count == 0 ? null : Rounded(litres.Sum()), day.Rain, Rounded(day.Wind), day.Low, day.High);
        }
        return csv.ToString();
    }

    private static double? Rounded(double? value) => value is { } v ? Math.Round(v, 1) : null;

    private static void Row(StringBuilder csv, params object?[] cells) => csv.AppendJoin(',', cells.Select(Cell)).Append("\r\n");

    private static string Cell(object? value)
    {
        if (value is not string text) return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        // A spreadsheet would run a name that starts like a formula.
        if (text.Length > 0 && "=+-@\t".Contains(text[0])) text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
