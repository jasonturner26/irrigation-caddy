using IrrigationCaddy.Application.Weather;

namespace IrrigationCaddy.Infrastructure.Weather;

/// <summary>Environment Canada's current alerts. See https://api.weather.gc.ca.</summary>
internal sealed class CanadianWarnings(WebReader web, TimeProvider time) : IWarningSource
{
    public bool Covers(Place p) => p is { Latitude: > 41.5 and < 84, Longitude: > -142 and < -52 };

    public Task<IReadOnlyList<WeatherWarning>> GetAsync(Place place, CancellationToken ct)
    {
        string Box(double edge) => $"{WebReader.Text(place.Longitude + edge)},{WebReader.Text(place.Latitude + edge)}";
        return web.GetAsync<IReadOnlyList<WeatherWarning>>(
            $"https://api.weather.gc.ca/collections/weather-alerts/items?f=json&lang=en&limit=20&bbox={Box(-0.001)},{Box(0.001)}",
            root =>
            [
                .. root.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties"))
                    .Where(p => p.Text("status_en") != "ended" && !(p.Date("expiration_datetime") < time.GetUtcNow().UtcDateTime))
                    .Select(p => new WeatherWarning(Capital(p.Text("alert_name_en") ?? "Weather alert"), p.Text("alert_text_en"), p.Text("feature_name_en"),
                        p.Date("event_end_datetime"), "Environment Canada"))
                    .DistinctBy(w => (w.Title, w.Text)),
            ], ct);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>The US National Weather Service's current alerts. See https://www.weather.gov/documentation/services-web-api.</summary>
internal sealed class AmericanWarnings(WebReader web) : IWarningSource
{
    public bool Covers(Place p) => p is { Latitude: > 17 and < 72, Longitude: > -180 and < -64 };

    public async Task<IReadOnlyList<WeatherWarning>> GetAsync(Place place, CancellationToken ct) => await web.GetAsync<IReadOnlyList<WeatherWarning>>(
        $"https://api.weather.gov/alerts/active?point={WebReader.Text(place.Latitude)},{WebReader.Text(place.Longitude)}",
        root =>
        [
            .. root.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties"))
                .Select(p => new WeatherWarning(p.Text("event") ?? "Weather alert", p.Text("headline"), p.Text("areaDesc"), p.Date("ends") ?? p.Date("expires"), "National Weather Service")),
        ], ct);
}
