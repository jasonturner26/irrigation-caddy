using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Programs;

/// <summary>Compares the weather with the rules. Each answer is a reason not to water, in plain words, or null.</summary>
public sealed class WeatherCheck(WeatherReport? report, WateringRules rules, Words words, DateTime nowUtc)
{
    /// <summary>The conditions measured now stand in for the forecast for this long.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromMinutes(30);
    /// <summary>How far over its limit the wind must go to break off a run under way, so that it doesn't stop and start.</summary>
    private const double Leeway = 1.2;

    public bool HasWeather => report is not null;

    /// <summary>Wind in the zone at any time from one moment to another.</summary>
    public string? Wind(Zone zone, DateTime fromUtc, DateTime toUtc, bool underWay = false)
    {
        if (report is null || !zone.MindsWind) return null;
        var margin = underWay ? Leeway : 1;
        var (wind, gust) = Strongest(fromUtc, underWay ? fromUtc : toUtc);
        if (zone.WindLimit(rules) is { } limit && wind > limit * margin) return $"wind of {words.Speed(wind)}";
        if (zone.WindRule == WindRule.Usual && rules.GustLimit is { } gustLimit && gust > gustLimit * margin) return $"gusts of {words.Speed(gust)}";
        return null;
    }

    private (double Wind, double Gust) Strongest(DateTime fromUtc, DateTime toUtc)
    {
        double wind = 0, gust = 0;
        if (fromUtc <= nowUtc + Soon && report!.Current is { } now) (wind, gust) = (now.Wind, now.Gust ?? 0);
        foreach (var hour in report!.Hours)
        {
            if (hour.EndUtc <= fromUtc || hour.StartUtc > toUtc) continue;
            if (report.Current is not null && hour.StartUtc <= nowUtc && hour.EndUtc > nowUtc) continue; // measured is better than forecast
            wind = Math.Max(wind, hour.Wind);
            gust = Math.Max(gust, hour.Gust ?? 0);
        }
        return (wind, gust);
    }

    /// <summary>The start of the first hour before the deadline in which the zone could run.</summary>
    public DateTime? CalmFrom(Zone zone, DateTime afterUtc, DateTime untilUtc) => report?.Hours
        .Where(h => h.EndUtc > afterUtc && h.StartUtc < untilUtc)
        .Where(h => Wind(zone, h.StartUtc < afterUtc ? afterUtc : h.StartUtc, h.EndUtc.AddMinutes(-1)) is null)
        .Select(h => (DateTime?)(h.StartUtc < afterUtc ? afterUtc : h.StartUtc)).FirstOrDefault();

    /// <summary>Rain that has fallen or is coming, and frost.</summary>
    /// <param name="countFallen">False where the soil's own account already holds the rain.</param>
    public string? RainOrFrost(Zone zone, DateTime atUtc, bool countFallen = true)
    {
        if (report is null) return null;
        if (!zone.Covered)
        {
            var fallen = Rain(atUtc.AddHours(-24), atUtc);
            if (countFallen && rules.RecentRain is { } recent && fallen >= recent) return $"{words.Depth(fallen)} of rain in the last 24 hours";
            var coming = report.Hours.Where(h => h.StartUtc >= atUtc.AddHours(-1) && h.StartUtc < atUtc.AddHours(24) && h.RainChance is null or >= 50).Sum(h => h.Rain);
            if (rules.ComingRain is { } limit && coming >= limit) return $"{words.Depth(coming)} of rain expected in the next 24 hours";
        }
        if (rules.Freeze is { } freeze && report.Hours.Where(h => h.EndUtc > atUtc && h.StartUtc < atUtc.AddHours(6)).Select(h => (double?)h.Temperature).Min() is { } low && low <= freeze)
            return $"frost risk, down to {words.Temperature(low)}";
        return null;
    }

    public double Rain(DateTime fromUtc, DateTime toUtc) =>
        report?.Hours.Where(h => h.EndUtc > fromUtc && h.EndUtc <= toUtc.AddMinutes(59)).Sum(h => h.Rain) ?? 0;
}
