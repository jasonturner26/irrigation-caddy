using System.Text.Json;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Infrastructure.Weather;

/// <summary>Free for non-commercial use and needs no key. See https://open-meteo.com/en/docs.</summary>
internal sealed class OpenMeteo(WebReader web, TimeProvider time) : IWeatherSource, IPlaceFinder
{
    private const string Current = "temperature_2m,relative_humidity_2m,precipitation,weather_code,wind_speed_10m,wind_gusts_10m,wind_direction_10m";
    private const string Hourly = "temperature_2m,precipitation,precipitation_probability,weather_code,wind_speed_10m,wind_gusts_10m,et0_fao_evapotranspiration,soil_moisture_9_to_27cm";

    public string Name => "Open-Meteo";
    public int Order => 0;
    public bool CanUse(AppSettings settings) => true;

    public Task<WeatherReport> GetAsync(Place place, AppSettings settings, CancellationToken ct) => web.GetAsync(
        $"https://api.open-meteo.com/v1/forecast?latitude={WebReader.Text(place.Latitude)}&longitude={WebReader.Text(place.Longitude)}" +
        $"&timezone=UTC&timeformat=unixtime&past_days=31&forecast_days=8&current={Current}&hourly={Hourly}",
        root =>
        {
            var now = root.GetProperty("current");
            var hours = root.GetProperty("hourly");
            var times = hours.GetProperty("time");
            var list = new List<WeatherHour>();
            for (var i = 0; i < times.GetArrayLength(); i++)
            {
                // The far end of the forecast can have gaps.
                if (hours.At("temperature_2m", i) is not { } temperature || hours.At("wind_speed_10m", i) is not { } wind) continue;
                // An hour's rain and evapotranspiration are listed under the time when that hour ends.
                double? Next(string name) => i + 1 < times.GetArrayLength() ? hours.At(name, i + 1) : null;
                list.Add(new WeatherHour(JsonReading.Time(times[i].GetDouble()), 1, temperature, Next("precipitation") ?? 0,
                    (int?)Next("precipitation_probability"), wind, hours.At("wind_gusts_10m", i), (int)(hours.At("weather_code", i) ?? 0),
                    Next("et0_fao_evapotranspiration"), hours.At("soil_moisture_9_to_27cm", i)));
            }
            if (list.Count == 0) throw new FormatException("No hours.");
            return new WeatherReport
            {
                Source = Name,
                FetchedAtUtc = time.GetUtcNow().UtcDateTime,
                Current = new CurrentWeather(now.Required("temperature_2m"), now.Number("relative_humidity_2m"), now.Number("precipitation") ?? 0,
                    now.Required("wind_speed_10m"), now.Number("wind_gusts_10m"), (int?)now.Number("wind_direction_10m"), (int)(now.Number("weather_code") ?? 0)),
                Hours = list,
            };
        }, ct);

    public Task<IReadOnlyList<PlaceMatch>> FindAsync(string name, CancellationToken ct) => web.GetAsync<IReadOnlyList<PlaceMatch>>(
        $"https://geocoding-api.open-meteo.com/v1/search?count=8&language=en&format=json&name={Uri.EscapeDataString(name)}",
        root => !root.TryGetProperty("results", out var results) ? [] :
        [
            .. results.EnumerateArray().Select(r => new PlaceMatch(r.Text("name") ?? name, r.Text("admin1"), r.Text("country"),
                r.Required("latitude"), r.Required("longitude"), r.Text("timezone"))),
        ], ct);
}
