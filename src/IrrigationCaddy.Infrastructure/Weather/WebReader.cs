using System.Globalization;
using System.Net;
using System.Text.Json;
using IrrigationCaddy.Application.Weather;

namespace IrrigationCaddy.Infrastructure.Weather;

/// <summary>Reads JSON from public services and reports every kind of failure as a <see cref="WeatherException"/>.</summary>
public sealed class WebReader(HttpClient http)
{
    internal async Task<T> GetAsync<T>(string url, Func<JsonElement, T> read, CancellationToken ct)
    {
        var host = new Uri(url).Host; // the whole address can hold a key, so it must stay out of messages
        try
        {
            using var response = await http.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new WeatherException("The key wasn't accepted. A new key can take a few hours to start working.");
            if (!response.IsSuccessStatusCode) throw new WeatherException($"{host} answered with error {(int)response.StatusCode}.");
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return read(json.RootElement);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new WeatherException($"{host} isn't answering.");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new WeatherException($"{host} sent something unexpected.", e);
        }
    }

    /// <summary>Rounded to about 100 m, which is closer than any forecast.</summary>
    internal static string Text(double coordinate) => coordinate.ToString("0.###", CultureInfo.InvariantCulture);
}

internal static class JsonReading
{
    public static double? Number(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static double Required(this JsonElement e, string name) => e.Number(name) ?? throw new FormatException($"No {name}.");

    public static string? Text(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? At(this JsonElement e, string name, int index) =>
        e.TryGetProperty(name, out var list) && list[index].ValueKind == JsonValueKind.Number ? list[index].GetDouble() : null;

    public static DateTime Time(double unixSeconds) => DateTimeOffset.FromUnixTimeSeconds((long)unixSeconds).UtcDateTime;

    public static DateTime? Date(this JsonElement e, string name) =>
        DateTimeOffset.TryParse(e.Text(name), System.Globalization.CultureInfo.InvariantCulture, out var date) ? date.UtcDateTime : null;
}
