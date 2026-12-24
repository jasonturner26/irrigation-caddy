using System.Net;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure.Weather;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class WeatherSourceTests
{
    private sealed class Canned(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(answer(request.RequestUri!.AbsoluteUri) is { } text
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }
                : new HttpResponseMessage(HttpStatusCode.Unauthorized));
    }

    private static readonly Place Somewhere = new(52.52, 13.41);
    private static readonly SkippingTime Time = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static WebReader Web(Func<string, string?> answer) => new(new HttpClient(new Canned(answer)));

    [Fact]
    public async Task Reads_Open_Meteo()
    {
        var source = new OpenMeteo(Web(_ => """
            {"current":{"time":1798132500,"temperature_2m":8.6,"relative_humidity_2m":78,"precipitation":0,"weather_code":3,"wind_speed_10m":18.4,"wind_gusts_10m":38.5,"wind_direction_10m":287},
             "hourly":{"time":[1797984000,1797987600,1797991200],"temperature_2m":[1.3,1.4,null],"precipitation":[9,0.4,0],"precipitation_probability":[0,70,0],"weather_code":[45,61,45],
             "wind_speed_10m":[3.4,2.9,4.8],"wind_gusts_10m":[9.4,7.9,11.9],"et0_fao_evapotranspiration":[0,0.1,0],"soil_moisture_9_to_27cm":[0.33,0.34,0.35]}}
            """), Time);
        var report = await source.GetAsync(Somewhere, new AppSettings(), Ct);
        Assert.Equal((18.4, 38.5, 287), (report.Current!.Wind, report.Current.Gust, report.Current.WindDirection));
        Assert.Equal(2, report.Hours.Count);
        // Rain that falls between 0:00 and 1:00 is listed at 1:00.
        Assert.Equal((0.4, 70, 0.1, 3.4), (report.Hours[0].Rain, report.Hours[0].RainChance, report.Hours[0].Evapotranspiration, report.Hours[0].Wind));
    }

    [Fact]
    public async Task Reads_the_wind_at_the_nearest_airport()
    {
        var now = Time.GetUtcNow().ToUnixTimeSeconds();
        var asked = "";
        var stations = new AirportStations(Web(url =>
        {
            asked = url;
            return $$"""
                [{"icaoId":"AAAA","obsTime":{{now - 600}},"temp":5,"dewp":5,"wdir":250,"wspd":10,"lat":52.9,"lon":13.4,"name":"Far, XX, DE"},
                 {"icaoId":"BBBB","obsTime":{{now - 8000}},"temp":5,"dewp":5,"wdir":250,"wspd":11,"lat":52.53,"lon":13.4,"name":"Stale, XX, DE"},
                 {"icaoId":"CCCC","obsTime":{{now - 900}},"temp":-2.2,"dewp":-10,"wdir":"VRB","wspd":19,"wgst":24,"lat":52.6,"lon":13.4,"name":"Near Field, XX, DE"},
                 {"icaoId":"DDDD","obsTime":{{now - 900}},"temp":1,"lat":52.52,"lon":13.41,"name":"No wind, XX, DE"}]
                """;
        }), Time);
        var found = await stations.GetAsync(Somewhere, Ct);
        Assert.Equal(("Near Field", 9, 35.2, 44.4, null, 55), (found!.Name, found.Kilometres, found.Wind, found.Gust, found.WindDirection, found.Humidity));
        Assert.Contains("bbox=51.9,12.4,53.2,14.5&", asked);
        Assert.Null(await new AirportStations(Web(_ => "[]"), Time).GetAsync(Somewhere, Ct));
    }

    [Fact]
    public async Task Reads_OpenWeather_in_the_same_units()
    {
        var source = new OpenWeather(Web(url => url.Contains("/weather?")
            ? """{"dt":1,"weather":[{"id":800}],"main":{"temp":12.5,"humidity":50},"wind":{"speed":10,"deg":200,"gust":15}}"""
            : """{"list":[{"dt":1797994800,"main":{"temp":9},"weather":[{"id":501}],"wind":{"speed":5},"pop":0.45,"rain":{"3h":2.1}}]}"""), Time);
        var report = await source.GetAsync(Somewhere, new AppSettings { OpenWeatherKey = "k" }, Ct);
        Assert.Equal((36, 54), (report.Current!.Wind, report.Current.Gust));
        var hour = Assert.Single(report.Hours);
        Assert.Equal((3, 2.1, 45, 18, 63), (hour.Hours, hour.Rain, hour.RainChance, hour.Wind, hour.Code));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797994800), new DateTimeOffset(hour.EndUtc));
    }

    [Fact]
    public async Task Says_when_a_key_is_refused_without_repeating_it()
    {
        var e = await Assert.ThrowsAsync<WeatherException>(() => new OpenWeather(Web(_ => null), Time).CheckAsync("my-secret", Ct));
        Assert.DoesNotContain("my-secret", e.ToString());
    }

    [Fact]
    public async Task Reports_nonsense_as_a_weather_problem() =>
        await Assert.ThrowsAsync<WeatherException>(() => new OpenMeteo(Web(_ => """{"hourly":{}}"""), Time).GetAsync(Somewhere, new AppSettings(), Ct));

    [Fact]
    public async Task Leaves_out_Canadian_warnings_that_are_over()
    {
        string Feature(string name, string status, string expires) =>
            $$"""{"properties":{"alert_name_en":"{{name}}","alert_text_en":"Text","status_en":"{{status}}","expiration_datetime":"{{expires}}","event_end_datetime":null} }""";
        var source = new CanadianWarnings(Web(_ => $$"""{"features":[{{Feature("wind warning", "issued", "2026-06-02T00:00:00Z")}},{{Feature("old", "issued", "2026-05-02T00:00:00Z")}},{{Feature("ended", "ended", "2026-06-02T00:00:00Z")}} ]}"""), Time);
        Assert.Equal("Wind warning", Assert.Single(await source.GetAsync(new Place(50, -110), Ct)).Title);
        Assert.False(source.Covers(Somewhere));
    }

    [Fact]
    public void Groups_hours_into_the_gardens_own_days()
    {
        var start = new DateTime(2026, 6, 1, 22, 0, 0, DateTimeKind.Utc);
        var hours = Enumerable.Range(0, 4).Select(i => new WeatherHour(start.AddHours(i), 1, 10 + i, 1, 10 * i, 5 + i, null, i, null, null));
        var days = WeatherDay.From(hours, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));
        Assert.Equal((new DateOnly(2026, 6, 2), 10.0, 13.0, 4.0, 30), (days.Single().Date, days[0].Low, days[0].High, days[0].Rain, days[0].RainChance));
    }
}
