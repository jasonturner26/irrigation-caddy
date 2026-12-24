using System.Text.Json;
using IrrigationCaddy.Application.Weather;

namespace IrrigationCaddy.Infrastructure.Weather;

/// <summary>Reports from the world's airports, gathered by the US Aviation Weather Center. See https://aviationweather.gov/data/api.</summary>
internal sealed class AirportStations(WebReader web, TimeProvider time) : INearbyStations
{
    private const double FarthestKm = 60;
    private const double KmhPerKnot = 1.852;

    public Task<Measurement?> GetAsync(Place place, CancellationToken ct = default)
    {
        // A box around the garden, rounded so that it doesn't give away more than it must.
        var high = FarthestKm / 111 + 0.1;
        var wide = Math.Min(20, high / Math.Max(0.05, Math.Cos(place.Latitude * Math.PI / 180)));
        static string Text(double degrees) => WebReader.Text(Math.Round(degrees, 1));
        var box = $"{Text(Math.Max(-90, place.Latitude - high))},{Text(Math.Max(-180, place.Longitude - wide))},{Text(Math.Min(90, place.Latitude + high))},{Text(Math.Min(180, place.Longitude + wide))}";
        var now = time.GetUtcNow().UtcDateTime;
        return web.GetAsync($"https://aviationweather.gov/api/data/metar?bbox={box}&format=json", root => root.EnumerateArray()
            .Where(s => s.Number("wspd") is not null)
            .Select(s => new Measurement(
                JsonReading.Time(s.Required("obsTime")), Name(s.Text("name") ?? s.Text("icaoId")!), Math.Round(Kilometres(place, new Place(s.Required("lat"), s.Required("lon")))),
                s.Number("temp"), Humidity(s.Number("temp"), s.Number("dewp")), Math.Round(s.Required("wspd") * KmhPerKnot, 1),
                s.Number("wgst") is { } gust ? Math.Round(gust * KmhPerKnot, 1) : null, s.Number("wdir") is { } direction ? (int)direction : null))
            .Where(m => m.Kilometres <= FarthestKm && m.IsFresh(now)).OrderBy(m => m.Kilometres).ThenByDescending(m => m.AtUtc).FirstOrDefault(), ct);
    }

    /// <summary>"Pontiac Muni, IL, US" is "Pontiac Muni" to someone who lives there.</summary>
    private static string Name(string name) => name.Split(',')[0].Trim();

    /// <summary>From the dew point, by the Magnus formula.</summary>
    private static double? Humidity(double? temperature, double? dewPoint)
    {
        static double Pressure(double t) => Math.Exp(17.625 * t / (243.04 + t));
        return temperature is { } t && dewPoint is { } d ? Math.Round(100 * Pressure(d) / Pressure(t)) : null;
    }

    private static double Kilometres(Place a, Place b)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180;
        var (dLat, dLon) = (Radians(b.Latitude - a.Latitude), Radians(b.Longitude - a.Longitude));
        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(Radians(a.Latitude)) * Math.Cos(Radians(b.Latitude)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Sqrt(h));
    }
}
