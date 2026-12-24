using System.Text.Json;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Infrastructure.Weather;

/// <summary>
/// An optional second source that needs a free key. It uses only the free plan's current weather and 3-hour
/// forecast, not One Call, which bills for calls over its daily allowance.
/// </summary>
internal sealed class OpenWeather(WebReader web, TimeProvider time) : IWeatherSource, IWeatherKeyChecker
{
    private const string Root = "https://api.openweathermap.org/data/2.5/";

    public string Name => "OpenWeather";
    public int Order => 1;
    public bool CanUse(AppSettings settings) => !string.IsNullOrEmpty(settings.OpenWeatherKey);

    private static string Url(string what, Place place, string key) =>
        $"{Root}{what}?units=metric&lat={WebReader.Text(place.Latitude)}&lon={WebReader.Text(place.Longitude)}&appid={Uri.EscapeDataString(key)}";

    public Task CheckAsync(string key, CancellationToken ct) => web.GetAsync(Url("weather", new Place(0, 0), key), r => r.Required("dt"), ct);

    public async Task<WeatherReport> GetAsync(Place place, AppSettings settings, CancellationToken ct)
    {
        var key = settings.OpenWeatherKey!;
        var current = await web.GetAsync(Url("weather", place, key), r => new CurrentWeather(
            r.GetProperty("main").Required("temp"), r.GetProperty("main").Number("humidity"), Amount(r, "rain", "1h") + Amount(r, "snow", "1h"),
            Speed(r, "speed") ?? 0, Speed(r, "gust"), (int?)r.GetProperty("wind").Number("deg"), Code(r)), ct);
        var hours = await web.GetAsync(Url("forecast", place, key), r => r.GetProperty("list").EnumerateArray().Select(e => new WeatherHour(
            JsonReading.Time(e.Required("dt")).AddHours(-3), 3, e.GetProperty("main").Required("temp"), Amount(e, "rain", "3h") + Amount(e, "snow", "3h"),
            (int?)(e.Number("pop") * 100), Speed(e, "speed") ?? 0, Speed(e, "gust"), Code(e), null, null)).ToList(), ct);
        return new WeatherReport { Source = Name, FetchedAtUtc = time.GetUtcNow().UtcDateTime, Current = current, Hours = hours };
    }

    private static double Amount(JsonElement e, string kind, string period) => e.TryGetProperty(kind, out var v) ? v.Number(period) ?? 0 : 0;

    /// <summary>Metres per second to km/h.</summary>
    private static double? Speed(JsonElement e, string name) => e.GetProperty("wind").Number(name) is { } v ? Math.Round(v * 3.6, 1) : null;

    /// <summary>Translates its condition ids to the nearest WMO code.</summary>
    private static int Code(JsonElement e) => (int)e.GetProperty("weather")[0].Required("id") switch
    {
        >= 200 and < 300 => 95,
        >= 300 and < 400 => 53,
        500 => 61,
        501 => 63,
        511 => 66,
        >= 502 and < 510 => 65,
        >= 520 and < 600 => 81,
        600 => 71,
        601 => 73,
        >= 602 and < 700 => 75,
        >= 700 and < 800 => 45,
        800 => 0,
        801 or 802 => 2,
        _ => 3,
    };
}
