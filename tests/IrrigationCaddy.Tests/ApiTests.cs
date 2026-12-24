using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Controllers.IrrigationCaddy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class ApiTests : IDisposable
{
    private sealed class FakeConnector(FakeCaddy device, TimeProvider time) : IControllerConnector
    {
        public string Type => "fake";
        public string DisplayName => "Fake";
        public bool NeedsAddress => true;
        public IIrrigationController Connect(string? address) =>
            new IrrigationCaddyController(new HttpClient(device, disposeHandler: false) { BaseAddress = new Uri("http://caddy/") }, time);
    }

    private const string Password = "correct horse";
    private readonly string _folder = Directory.CreateTempSubdirectory("irrigation-tests").FullName;
    private readonly SkippingTime _time = new();
    private readonly FakeCaddy _device;
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ApiTests()
    {
        _device = new FakeCaddy(_time);
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("DataFolder", _folder)
            .UseSetting("Logging:LogLevel:Default", "None")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "None")
            .UseSetting("Logging:LogLevel:Microsoft.Hosting.Lifetime", "None")
            .ConfigureTestServices(s =>
            {
                s.Remove(s.Single(d => d.ImplementationType == typeof(Application.Watering.ControllerMonitor))); // tests poll by hand
                s.AddSingleton<IControllerConnector>(new FakeConnector(_device, _time));
            }));
        _client = Client();
    }

    private HttpClient Client()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "test");
        return client;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, HttpClient? client = null) =>
        await (client ?? _client).SendAsync(new HttpRequestMessage(method, "/api" + path) { Content = JsonContent.Create(body ?? new { }) }, Ct);

    private async Task Ok(HttpMethod method, string path, object? body = null)
    {
        var response = await Send(method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private async Task<JsonElement> Get(string path) => await _client.GetFromJsonAsync<JsonElement>("/api" + path, Ct);

    private async Task SetUp()
    {
        await Ok(HttpMethod.Post, "/setup/user", new { name = "Ann", password = Password });
        await Ok(HttpMethod.Put, "/controller", new { type = "fake", address = "caddy" });
    }

    private static object Run(int zone, int minutes) => new { zones = new[] { new { zone, minutes } } };

    [Theory]
    [InlineData("GET", "/status")]
    [InlineData("GET", "/settings")]
    [InlineData("GET", "/zones")]
    [InlineData("GET", "/programs")]
    [InlineData("GET", "/history")]
    [InlineData("GET", "/users")]
    [InlineData("GET", "/controllers")]
    [InlineData("POST", "/runs")]
    [InlineData("DELETE", "/runs/current")]
    [InlineData("POST", "/runs/current/skip")]
    [InlineData("PUT", "/controller")]
    [InlineData("POST", "/controller/test")]
    [InlineData("PUT", "/controller/power")]
    [InlineData("PUT", "/winter-mode")]
    [InlineData("PUT", "/programs/1")]
    [InlineData("PUT", "/settings")]
    [InlineData("PUT", "/zones")]
    [InlineData("POST", "/users")]
    [InlineData("PUT", "/password")]
    public async Task Strangers_can_do_nothing(string method, string path)
    {
        await SetUp();
        var response = await Send(new HttpMethod(method), path, client: Client());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_live_feed_needs_a_user() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsync("/live/negotiate", null, Ct)).StatusCode);

    [Fact]
    public async Task Setup_works_only_once()
    {
        Assert.True((await Get("/session")).GetProperty("needsFirstUser").GetBoolean());
        await SetUp();
        var second = await Send(HttpMethod.Post, "/setup/user", new { name = "Eve", password = Password }, Client());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Signs_in_with_the_right_password_only()
    {
        await SetUp();
        var other = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/session", new { name = "Ann", password = "wrong" }, other)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/session", new { name = "Nobody", password = Password }, other)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/session", new { name = "ann", password = Password }, other)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_other_sessions()
    {
        await SetUp();
        var other = Client();
        await Send(HttpMethod.Post, "/session", new { name = "Ann", password = Password }, other);
        await Ok(HttpMethod.Put, "/password", new { currentPassword = Password, newPassword = "battery staple" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/zones", Ct)).StatusCode);
        await Get("/zones");
    }

    [Fact]
    public async Task Slows_down_password_guessing()
    {
        await SetUp();
        HttpStatusCode last = 0;
        for (var i = 0; i < 12; i++) last = (await Send(HttpMethod.Post, "/session", new { name = "Ann", password = "wrong" })).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task Refuses_changes_sent_from_another_website()
    {
        await SetUp();
        _client.DefaultRequestHeaders.Remove("X-Requested-With");
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/runs", Run(1, 1))).StatusCode);
    }

    [Fact]
    public async Task Brings_in_zones_and_keeps_names_when_reconnecting()
    {
        await SetUp();
        var zones = await Get("/zones");
        Assert.Equal(9, zones.GetArrayLength());
        Assert.Equal(["Lawn", "odd na\"me", "Zone 3"], zones.EnumerateArray().Take(3).Select(z => z.GetProperty("name").GetString()));

        await Ok(HttpMethod.Put, "/zones", zones.EnumerateArray().Select(z => new { number = z.GetProperty("number").GetInt32(), name = "Bed " + z.GetProperty("number"), inUse = true, defaultMinutes = 7 }));
        await Ok(HttpMethod.Put, "/controller", new { type = "fake", address = "caddy" });
        Assert.Equal("Bed 1", (await Get("/zones"))[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Waters_a_zone_and_records_it()
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/runs", Run(3, 5));
        Assert.Equal(3, (await Get("/status")).GetProperty("status").GetProperty("active").GetProperty("zone").GetInt32());
        await Ok(HttpMethod.Delete, "/runs/current");
        var run = Assert.Single((await Get("/history")).EnumerateArray());
        Assert.Equal(("Ann", "App", "Stopped"), (run.GetProperty("startedBy").GetString(), run.GetProperty("source").GetString(), run.GetProperty("outcome").GetString()));
    }

    [Theory]
    [InlineData(1, 61)]
    [InlineData(1, 0)]
    [InlineData(10, 5)]
    public async Task Refuses_runs_outside_the_limits(int zone, int minutes)
    {
        await SetUp();
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/runs", Run(zone, minutes))).StatusCode);
        Assert.False(_device.HasAnythingPending);
    }

    [Fact]
    public async Task Does_not_start_on_top_of_the_controllers_own_program()
    {
        await SetUp();
        _device.StartOwnProgram(1, (2, 20));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/runs", Run(1, 5))).StatusCode);
    }

    [Fact]
    public async Task Winter_mode_stops_watering_and_keeps_the_controller_off()
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/runs", Run(3, 5));
        await Ok(HttpMethod.Put, "/winter-mode", new { on = true });
        Assert.False(_device.Enabled);
        Assert.False(_device.HasAnythingPending);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/runs", Run(3, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, "/controller/power", new { on = true })).StatusCode);

        _device.Enabled = true; // someone uses the controller's own page
        await _app.Services.GetRequiredService<Application.Watering.WateringService>().PollAsync(Ct);
        Assert.False(_device.Enabled);

        await Ok(HttpMethod.Put, "/winter-mode", new { on = false });
        Assert.True(_device.Enabled);
        Assert.False(_device.HasAnythingPending);
    }

    [Fact]
    public async Task Winter_mode_holds_even_if_the_controller_was_unreachable()
    {
        await SetUp();
        _device.Down = true;
        await Send(HttpMethod.Put, "/winter-mode", new { on = true });
        _device.Down = false;
        await _app.Services.GetRequiredService<Application.Watering.WateringService>().PollAsync(Ct);
        Assert.False(_device.Enabled);
    }

    [Fact]
    public async Task Corrects_the_controllers_clock()
    {
        _device.ClockError = TimeSpan.FromDays(-51);
        await SetUp();
        await Ok(HttpMethod.Put, "/settings", new { units = "Imperial", clockFormat = "Hours12", timeZone = "America/New_York", maxRunMinutes = 45, keepControllerClockCorrect = true });
        await _app.Services.GetRequiredService<Application.Watering.WateringService>().PollAsync(Ct);
        // The fake runs on UTC, and New York is four hours behind it in June. The test server's own clock says what time it is.
        var expected = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "America/New_York");
        Assert.Equal(expected, _time.GetUtcNow().UtcDateTime + _device.ClockError, TimeSpan.FromSeconds(10));
        Assert.Equal("Imperial", (await Get("/settings")).GetProperty("units").GetString());
    }

    [Fact]
    public async Task Edits_the_controllers_programs()
    {
        await SetUp();
        var program = new { number = 1, enabled = true, days = new[] { "Monday" }, parity = "Any", everyNDays = 0, startTimes = new[] { "05:30:00" }, zoneMinutes = new[] { 10, 0, 0, 0, 0, 0, 0, 0, 0 } };
        await Ok(HttpMethod.Put, "/programs/1", program);
        var saved = (await Get("/programs")).GetProperty("programs")[0];
        Assert.Equal("Monday", saved.GetProperty("days")[0].GetString());
        Assert.Equal("05:30:00", saved.GetProperty("startTimes")[0].GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, "/programs/1", program with { days = [], parity = "Odd" })).StatusCode);
    }

    [Fact]
    public async Task Says_when_contact_is_lost()
    {
        await SetUp();
        _device.Down = true;
        Assert.Equal(HttpStatusCode.BadGateway, (await Send(HttpMethod.Post, "/runs", Run(1, 1))).StatusCode);
        Assert.Equal("Lost", (await Get("/status")).GetProperty("connection").GetString());
    }

    public void Dispose()
    {
        _app.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
