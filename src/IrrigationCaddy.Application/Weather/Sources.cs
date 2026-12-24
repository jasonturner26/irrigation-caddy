using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Weather;

/// <summary>A weather service couldn't be reached or gave an answer that makes no sense.</summary>
public sealed class WeatherException(string message, Exception? inner = null) : Exception(message, inner);

public interface IWeatherSource
{
    string Name { get; }
    /// <summary>Lower numbers are asked first. The others stand in when it fails.</summary>
    int Order { get; }
    bool CanUse(AppSettings settings);
    Task<WeatherReport> GetAsync(Place place, AppSettings settings, CancellationToken ct = default);
}

public interface IWarningSource
{
    bool Covers(Place place);
    Task<IReadOnlyList<WeatherWarning>> GetAsync(Place place, CancellationToken ct = default);
}

public interface IPlaceFinder
{
    Task<IReadOnlyList<PlaceMatch>> FindAsync(string name, CancellationToken ct = default);
}

public interface IWeatherKeyChecker
{
    /// <summary>Throws a <see cref="WeatherException"/> that says what is wrong with the key.</summary>
    Task CheckAsync(string key, CancellationToken ct = default);
}
