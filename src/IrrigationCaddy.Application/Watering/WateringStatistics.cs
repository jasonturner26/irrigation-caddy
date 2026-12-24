using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Watering;

public sealed record DayWatering(DateOnly Date, IReadOnlyList<ZoneMinutes> Zones);
public sealed record ZoneMinutes(int Zone, double Minutes);

public static class WateringStatistics
{
    /// <summary>Minutes watered per zone on each of the last days, today included, in the garden's time zone.</summary>
    public static async Task<IReadOnlyList<DayWatering>> ByDayAsync(IRunStore runs, TimeZoneInfo zone, DateTime nowUtc, int days, CancellationToken ct)
    {
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
        var first = Day(nowUtc).AddDays(1 - days);
        // Two days of slack covers any time zone and clock change; the grouping below is exact.
        var found = await runs.GetSinceAsync(nowUtc.AddDays(-days - 1), ct);
        var byDay = found.ToLookup(r => Day(r.StartedAtUtc));
        return
        [
            .. Enumerable.Range(0, days).Select(first.AddDays).Select(date => new DayWatering(date,
            [
                .. byDay[date].GroupBy(r => r.ZoneNumber).OrderBy(g => g.Key)
                    .Select(g => new ZoneMinutes(g.Key, Math.Round(g.Sum(r => ((r.EndedAtUtc ?? nowUtc) - r.StartedAtUtc).TotalMinutes), 1))),
            ])),
        ];
    }
}
