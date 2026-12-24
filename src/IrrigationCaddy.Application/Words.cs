using System.Globalization;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application;

/// <summary>Writes amounts and times the way the settings ask, for reasons and alerts.</summary>
public sealed class Words(AppSettings settings)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone);
    private bool Imperial => settings.Units == UnitSystem.Imperial;

    private static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    public string Speed(double kmh) => Imperial ? $"{Number(kmh * 0.621371, "0")} mph" : $"{Number(kmh, "0")} km/h";
    public string Depth(double mm) => Imperial ? $"{Number(mm / 25.4, "0.##")} in" : $"{Number(mm, "0.#")} mm";
    public string Temperature(double c) => Imperial ? $"{Number(c * 1.8 + 32, "0")} °F" : $"{Number(c, "0")} °C";
    public string Volume(double litres) => Imperial ? $"{Number(litres * 0.264172, "#,0")} gal" : $"{Number(litres, "#,0")} L";
    public string Minutes(double minutes) => minutes < 90 ? $"{Number(minutes, "0")} minutes" : $"{Number(minutes / 60, "0.#")} hours";
    public string Time(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, _zone).ToString(settings.ClockFormat == ClockFormat.Hours12 ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);
    public static string List(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count < 2 ? string.Concat(all) : $"{string.Join(", ", all[..^1])} and {all[^1]}";
    }

    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
