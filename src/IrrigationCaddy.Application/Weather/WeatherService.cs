using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Weather;

public sealed record WeatherState(WeatherReport? Report, IReadOnlyList<WeatherWarning> Warnings, string? Problem);

/// <summary>Keeps the weather for the garden up to date, and goes on with the last good report when no source answers.</summary>
public sealed class WeatherService(IServiceScopeFactory scopes, IEnumerable<IWeatherSource> sources, IEnumerable<IWarningSource> warningSources,
    TimeProvider time, ILogger<WeatherService> log)
{
    /// <summary>Older reports say too little about the wind to act on.</summary>
    public static readonly TimeSpan TooOld = TimeSpan.FromHours(6);

    private readonly IReadOnlyList<IWeatherSource> _sources = [.. sources.OrderBy(s => s.Order)];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Place? _place;

    public WeatherState Current { get; private set; } = new(null, [], null);

    /// <summary>The last report, unless it is too old to rely on.</summary>
    public WeatherReport? Usable => Current.Report is { } r && time.GetUtcNow().UtcDateTime - r.FetchedAtUtc < TooOld ? r : null;

    /// <returns>True if a fresh report came in.</returns>
    public async Task<bool> RefreshAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
            if (settings is not { Latitude: { } latitude, Longitude: { } longitude })
            {
                _place = null;
                Current = new WeatherState(null, [], null);
                return false;
            }
            var place = new Place(latitude, longitude);
            if (_place != place) Current = new WeatherState(null, [], null); // weather from the old place is of no use
            _place = place;

            var warnings = await GetWarningsAsync(place, ct);
            foreach (var source in _sources.Where(s => s.CanUse(settings)))
            {
                try
                {
                    Current = new WeatherState(await source.GetAsync(place, settings, ct), warnings, null);
                    await KeepDaysAsync(scope.ServiceProvider.GetRequiredService<IDailyWeatherStore>(), TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone), ct);
                    return true;
                }
                catch (WeatherException e) { log.LogWarning(e, "No weather from {Source}", source.Name); }
            }
            Current = Current with { Warnings = warnings, Problem = "The weather services aren't answering." };
            return false;
        }
        finally { _lock.Release(); }
    }

    /// <summary>Remembers today and the days before. Only whole days, since not every source knows the past.</summary>
    private Task KeepDaysAsync(IDailyWeatherStore store, TimeZoneInfo zone, CancellationToken ct)
    {
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
        var today = Day(time.GetUtcNow().UtcDateTime);
        var whole = Current.Report!.Hours.GroupBy(h => Day(h.StartUtc)).Where(g => g.Key <= today && g.Sum(h => h.Hours) >= 23).SelectMany(g => g);
        return store.SaveAsync([.. WeatherDay.From(whole, zone).Select(d => new DailyWeather
        {
            Date = d.Date, Low = d.Low, High = d.High, Rain = d.Rain, Wind = d.Wind, Gust = d.Gust, Evapotranspiration = d.Evapotranspiration,
        })], ct);
    }

    private async Task<IReadOnlyList<WeatherWarning>> GetWarningsAsync(Place place, CancellationToken ct)
    {
        var found = new List<WeatherWarning>();
        foreach (var source in warningSources.Where(s => s.Covers(place)))
        {
            try { found.AddRange(await source.GetAsync(place, ct)); }
            catch (WeatherException e) { log.LogWarning(e, "Couldn't read the weather warnings"); }
        }
        return found;
    }
}

public sealed class WeatherMonitor(WeatherService weather, TimeProvider time, ILogger<WeatherMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = TimeSpan.FromMinutes(5);
            try { if (await weather.RefreshAsync(stoppingToken)) wait = TimeSpan.FromMinutes(15); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError(e, "Reading the weather failed"); }
            try { await Task.Delay(wait, time, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
