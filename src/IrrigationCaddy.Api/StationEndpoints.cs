using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Api;

public sealed record StationEdit(bool UseNearby);

public static class StationEndpoints
{
    public const string Path = "/station";

    public static void MapStations(this RouteGroupBuilder api)
    {
        api.MapGet("/stations", async (ISettingsStore settings, WeatherService weather, CancellationToken ct) =>
        {
            var s = (await settings.GetAsync(ct)).Stations;
            return new { s.UseNearby, ownPath = s.OwnKey is null ? null : $"{Path}/{s.OwnKey}", weather.Nearby, weather.Own };
        });
        api.MapPut("/stations", async (StationEdit edit, ISettingsStore settings, WeatherService weather) =>
        {
            await settings.UpdateAsync(s => s.Stations = s.Stations with { UseNearby = edit.UseNearby });
            await weather.RefreshAsync(CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/stations/own", async (ISettingsStore settings) =>
        {
            // Short, since some stations take only a few characters.
            await settings.UpdateAsync(s => s.Stations = s.Stations with { OwnKey = RandomNumberGenerator.GetHexString(20, lowercase: true) });
            return Results.NoContent();
        });
        api.MapDelete("/stations/own", async (ISettingsStore settings, WeatherService weather) =>
        {
            await settings.UpdateAsync(s => s.Stations = s.Stations with { OwnKey = null });
            weather.ForgetOwn();
            return Results.NoContent();
        });
    }

    /// <summary>
    /// Where a weather station sends its reports: the "customized server" of Ecowitt, Froggit, Ambient Weather and others.
    /// They can't sign in, so the address holds a secret. All it allows is to report weather.
    /// </summary>
    public static void MapOwnStation(this WebApplication app) =>
        app.MapMethods(Path + "/{key}", ["GET", "POST"], async (string key, HttpRequest request, ISettingsStore settings, WeatherService weather, TimeProvider time) =>
        {
            var expected = (await settings.GetAsync()).Stations.OwnKey;
            if (expected is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(expected))) return Results.NotFound();
            var form = request.HasFormContentType ? await request.ReadFormAsync() : null;
            double? Number(string name, double min, double max, Func<double, double> convert) =>
                double.TryParse(form is not null && form.TryGetValue(name, out var v) ? v : request.Query[name], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                    && convert(n) is var value && value >= min && value <= max ? Math.Round(value, 2) : null; // stations send -9999 for a lost sensor
            var report = new Measurement(time.GetUtcNow().UtcDateTime, null, null,
                Number("tempf", -80, 70, f => (f - 32) / 1.8), Number("humidity", 0, 100, n => n),
                Number("windspeedmph", 0, 400, n => n * 1.609344), Number("windgustmph", 0, 400, n => n * 1.609344), (int?)Number("winddir", 0, 360, n => n),
                Number("dailyrainin", 0, 2000, n => n * 25.4));
            if (report is { Temperature: null, Wind: null, RainToday: null }) return Results.Problem("There is no weather in this report.", statusCode: 400);
            await weather.ReportAsync(report, CancellationToken.None);
            return Results.Text("OK");
        }).AllowAnonymous().RequireRateLimiting(Endpoints.StationLimit).DisableAntiforgery();
}
