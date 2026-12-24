using System.Net;
using System.Text.Json;
using IrrigationCaddy.Application.Weather;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>A garden with its own weather station.</summary>
public sealed class StationTests : AppTests
{
    private async Task<string> SetUpStation()
    {
        await SetUp();
        await Ok(HttpMethod.Put, "/location", new { latitude = 40, longitude = 10 });
        await Ok(HttpMethod.Post, "/stations/own");
        return (await Get("/stations")).GetProperty("ownPath").GetString()!;
    }

    private Task<HttpResponseMessage> Report(string path, double rainInches, double windMph = 3) => _app.CreateClient().PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["PASSKEY"] = "x", ["tempf"] = "50", ["humidity"] = "-9999", ["windspeedmph"] = $"{windMph}", ["windgustmph"] = "40", ["winddir"] = "237", ["dailyrainin"] = $"{rainInches}",
    }), Ct);

    [Fact]
    public async Task Its_wind_replaces_the_estimate_until_it_falls_silent()
    {
        var path = await SetUpStation();
        Assert.Equal(18, (await Get("/weather")).GetProperty("current").GetProperty("wind").GetDouble());
        Assert.Equal(HttpStatusCode.OK, (await Report(path, 0)).StatusCode);
        var now = (await Get("/weather")).GetProperty("current");
        Assert.Equal((4.83, 64.37, 10, 40), (now.GetProperty("wind").GetDouble(), now.GetProperty("gust").GetDouble(), now.GetProperty("temperature").GetDouble(), now.GetProperty("humidity").GetDouble()));

        _time.Advance(TimeSpan.FromMinutes(30));
        await _app.Services.GetRequiredService<WeatherService>().RefreshAsync(Ct);
        var weather = await Get("/weather");
        Assert.Equal(18, weather.GetProperty("current").GetProperty("wind").GetDouble());
        Assert.Equal(JsonValueKind.Null, weather.GetProperty("measured").ValueKind);
    }

    [Fact]
    public async Task Its_rain_counts_from_hour_to_hour_and_across_midnight()
    {
        var path = await SetUpStation();
        await Report(path, 0.5); // fell before anyone watched
        foreach (var inches in new[] { 0.5, 0.7, 0.1 }) // the last after the station's midnight
        {
            _time.Advance(TimeSpan.FromHours(1));
            await Report(path, inches);
        }
        _time.Advance(TimeSpan.FromHours(1));
        await _app.Services.GetRequiredService<WeatherService>().RefreshAsync(Ct);
        var now = _time.GetUtcNow().UtcDateTime;
        var past = _app.Services.GetRequiredService<WeatherService>().Current.Report!.Hours.Where(h => h.EndUtc <= now && h.StartUtc > now.AddHours(-5)).Select(h => h.Rain).ToList();
        Assert.Equal([0, 5.08, 2.54], past.TakeLast(3));
    }

    [Fact]
    public async Task Only_the_secret_address_takes_reports()
    {
        var path = await SetUpStation();
        Assert.Equal(HttpStatusCode.NotFound, (await Report("/station/guess", 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _app.CreateClient().GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _app.CreateClient().GetAsync(path + "?ID=a&tempf=60&windspeedmph=1", Ct)).StatusCode);
        await Ok(HttpMethod.Delete, "/stations/own");
        Assert.Equal(HttpStatusCode.NotFound, (await Report(path, 0)).StatusCode);
    }
}
