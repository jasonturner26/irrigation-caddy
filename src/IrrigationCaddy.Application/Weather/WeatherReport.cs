namespace IrrigationCaddy.Application.Weather;

public readonly record struct Place(double Latitude, double Longitude);

public sealed record PlaceMatch(string Name, string? Region, string? Country, double Latitude, double Longitude, string? TimeZone);

/// <summary>Metric throughout: °C, mm and km/h.</summary>
public sealed record WeatherReport
{
    public required string Source { get; init; }
    public required DateTime FetchedAtUtc { get; init; }
    public CurrentWeather? Current { get; init; }
    /// <summary>The station that <see cref="Current"/> was measured with, or null if it is only an estimate.</summary>
    public Measurement? Measured { get; init; }
    /// <summary>In order, from a day or two ago to several days ahead. Not every source covers the past.</summary>
    public required IReadOnlyList<WeatherHour> Hours { get; init; }
}

/// <param name="Code">A WMO weather code, as used by Open-Meteo.</param>
public sealed record CurrentWeather(double Temperature, double? Humidity, double Rain, double Wind, double? Gust, int? WindDirection, int Code);

/// <param name="Hours">How long the entry covers. Some sources forecast in steps of 3 hours.</param>
/// <param name="Rain">All precipitation over the entry's hours.</param>
/// <param name="Evapotranspiration">How much water well-watered grass would lose over the entry's hours.</param>
/// <param name="SoilMoisture">Modelled share of water in the soil at root depth, from 0 to 1.</param>
public sealed record WeatherHour(
    DateTime StartUtc, int Hours, double Temperature, double Rain, int? RainChance, double Wind, double? Gust, int Code,
    double? Evapotranspiration, double? SoilMoisture)
{
    public DateTime EndUtc => StartUtc.AddHours(Hours);
}

/// <summary>Totals and extremes for one day in the garden's time zone.</summary>
public sealed record WeatherDay(
    DateOnly Date, double Low, double High, double Rain, int? RainChance, double Wind, double? Gust, int Code, double? Evapotranspiration)
{
    public static IReadOnlyList<WeatherDay> From(IEnumerable<WeatherHour> hours, TimeZoneInfo zone) =>
    [
        .. hours.GroupBy(h => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(h.StartUtc, zone))).OrderBy(g => g.Key).Select(g => new WeatherDay(
            g.Key, g.Min(h => h.Temperature), g.Max(h => h.Temperature), Math.Round(g.Sum(h => h.Rain), 1), g.Max(h => h.RainChance),
            g.Max(h => h.Wind), g.Max(h => h.Gust), g.Max(h => h.Code),
            g.All(h => h.Evapotranspiration is null) ? null : Math.Round(g.Sum(h => h.Evapotranspiration ?? 0), 2))),
    ];
}

public sealed record WeatherWarning(string Title, string? Text, string? Area, DateTime? EndsUtc, string Source);
