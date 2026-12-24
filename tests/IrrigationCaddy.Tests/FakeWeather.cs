using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Tests;

/// <summary>Calm, dry weather for 10 days, unless a test changes an hour.</summary>
public sealed class FakeWeather(TimeProvider time) : IWeatherSource, IPlaceFinder, IWeatherKeyChecker
{
    public bool Down { get; set; }
    public Func<WeatherHour, WeatherHour> Change { get; set; } = h => h;

    public CurrentWeather Current { get; set; } = new(20, 40, 0, 18, 25, 270, 0);

    public string Name => "Fake";
    public int Order => 0;
    public bool CanUse(AppSettings settings) => true;

    public Task<WeatherReport> GetAsync(Place place, AppSettings settings, CancellationToken ct = default)
    {
        if (Down) throw new WeatherException("Down");
        var now = time.GetUtcNow().UtcDateTime;
        return Task.FromResult(new WeatherReport
        {
            Source = Name,
            FetchedAtUtc = now,
            Current = Current,
            Hours = [.. Enumerable.Range(-168, 336).Select(i => Change(new WeatherHour(now.Date.AddHours(now.Hour + i), 1, 20, 0, 0, 8, 12, 0, 0.2, 0.25)))],
        });
    }

    public Task<IReadOnlyList<PlaceMatch>> FindAsync(string name, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PlaceMatch>>([new PlaceMatch("Paris", "Île-de-France", "France", 48.85, 2.35, "Europe/Paris")]);

    public Task CheckAsync(string key, CancellationToken ct = default) => key == "bad" ? throw new WeatherException("Bad key") : Task.CompletedTask;
}
