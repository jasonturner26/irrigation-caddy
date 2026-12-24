using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Weather;

/// <summary>Real measurements, in °C, km/h and mm. Null for what the station doesn't measure.</summary>
/// <param name="Name">Null for the garden's own station.</param>
/// <param name="RainToday">mm since the station's midnight.</param>
public sealed record Measurement(DateTime AtUtc, string? Name, double? Kilometres, double? Temperature, double? Humidity, double? Wind, double? Gust, int? WindDirection, double? RainToday = null)
{
    /// <summary>Airports report once an hour, a few minutes late.</summary>
    private static readonly TimeSpan NearbyLasts = TimeSpan.FromMinutes(90);
    private static readonly TimeSpan OwnLasts = TimeSpan.FromMinutes(20);

    public bool IsFresh(DateTime nowUtc) => nowUtc - AtUtc < (Name is null ? OwnLasts : NearbyLasts);
}

public interface INearbyStations
{
    /// <summary>The nearest station with a fresh report of the wind, or null if none is near enough.</summary>
    Task<Measurement?> GetAsync(Place place, CancellationToken ct = default);
}

/// <summary>Puts measurements in the place of forecasts.</summary>
public static class Measuring
{
    /// <summary>Adds a report of the garden's own station to what is known about its hour.</summary>
    /// <param name="last">The latest hour before or at the report, if any.</param>
    public static StationHour Add(Measurement report, StationHour? last)
    {
        var start = new DateTime(report.AtUtc.Year, report.AtUtc.Month, report.AtUtc.Day, report.AtUtc.Hour, 0, 0, DateTimeKind.Utc);
        var hour = last?.StartUtc == start ? last : new StationHour { StartUtc = start };
        if (report.RainToday is { } counter)
        {
            // The counter starts again at midnight. Without an earlier one, nobody knows when the rain fell.
            if (last?.RainCounter is { } before) hour.Rain = Math.Round(hour.Rain + (counter >= before ? counter - before : counter), 2);
            hour.RainCounter = counter;
        }
        hour.Wind = Max(hour.Wind, report.Wind);
        hour.Gust = Max(hour.Gust, report.Gust);
        return hour;
    }

    /// <param name="own">Hours from the garden's own station, in order. The first is left out, since it can be a part of one.</param>
    public static WeatherReport Apply(WeatherReport report, Measurement? now, IReadOnlyList<StationHour> own, DateTime nowUtc)
    {
        var measured = own.Skip(1).Where(h => h.StartUtc.AddHours(1) <= nowUtc).ToDictionary(h => h.StartUtc);
        var hours = measured.Count == 0 ? report.Hours : [.. report.Hours.Select(h => h.Hours == 1 && measured.TryGetValue(h.StartUtc, out var m)
            ? h with { Rain = m.RainCounter is null ? h.Rain : m.Rain, Wind = m.Wind ?? h.Wind, Gust = m.Gust ?? (m.Wind is null ? h.Gust : null) } : h)];
        var current = report.Current is not { } c || now is null ? report.Current : c with
        {
            Temperature = now.Temperature ?? c.Temperature,
            Humidity = now.Humidity ?? c.Humidity,
            Wind = now.Wind ?? c.Wind,
            // Airports leave gusts out when there are none worth telling.
            Gust = now.Wind is null ? c.Gust : now.Gust,
            WindDirection = now.Wind is null ? c.WindDirection : now.WindDirection,
        };
        return report with { Hours = hours, Current = current, Measured = report.Current is null ? null : now };
    }

    private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
}
