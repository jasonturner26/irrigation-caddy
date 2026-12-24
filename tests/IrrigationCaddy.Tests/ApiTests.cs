using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class ApiTests : AppTests
{
    private static readonly string[] Private =
    [
        "GET /status",
        "GET /settings",
        "GET /zones",
        "GET /programs",
        "GET /history",
        "GET /users",
        "GET /weather",
        "GET /places?name=paris",
        "GET /dashboard",
        "GET /quick-starts",
        "GET /reports?from=2026-06-01&to=2026-06-02",
        "GET /reports/runs.csv?from=2026-06-01&to=2026-06-02",
        "GET /reports/days.csv?from=2026-06-01&to=2026-06-02",
        "PUT /water-price",
        "GET /soil",
        "GET /stations",
        "PUT /stations",
        "POST /stations/own",
        "DELETE /stations/own",
        "GET /home-assistant",
        "PUT /home-assistant",
        "GET /keys",
        "POST /keys",
        "DELETE /keys/a0000000-0000-0000-0000-000000000001",
        "GET /connect?clientId=x&redirectUri=y",
        "POST /connect",
        "POST /quick-starts/a0000000-0000-0000-0000-000000000001/run",
        "PUT /soil/1/reading",
        "PUT /dashboard",
        "PUT /location",
        "PUT /weather-key",
        "PUT /profile",
        "PUT /controller/options",
        "POST /quick-starts",
        "POST /runs/current/pause",
        "POST /runs/current/resume",
        "POST /runs/current/extend",
        "POST /runs/current/go",
        "POST /runs",
        "DELETE /runs/current",
        "POST /runs/current/skip",
        "PUT /controller",
        "POST /controller/test",
        "PUT /controller/power",
        "PUT /winter-mode",
        "GET /program-runs",
        "GET /upcoming",
        "GET /rules",
        "GET /alerts",
        "GET /controller/programs",
        "POST /programs",
        "PUT /programs/a0000000-0000-0000-0000-000000000001",
        "DELETE /programs/a0000000-0000-0000-0000-000000000001",
        "POST /programs/a0000000-0000-0000-0000-000000000001/run",
        "POST /programs/import",
        "PUT /programs-pause",
        "POST /upcoming/skip",
        "POST /upcoming/unskip",
        "PUT /rules",
        "PUT /alerts",
        "PUT /alerts/delivery",
        "POST /alerts/test",
        "POST /alerts/push-key",
        "POST /alerts/devices",
        "DELETE /alerts/devices",
        "PUT /settings",
        "PUT /zones",
        "POST /users",
        "PUT /password",
    ];

    [Fact]
    public async Task Strangers_can_do_nothing()
    {
        await SetUp();
        var stranger = Client();
        foreach (var (method, path) in Private.Select(p => p.Split(' ')).Select(p => (p[0], p[1])))
        {
            var response = await Send(new HttpMethod(method), path, client: stranger);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task The_live_feed_needs_a_user() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsync("/live/negotiate", null, Ct)).StatusCode);

    [Fact]
    public async Task Setup_works_only_once()
    {
        Assert.True((await Get("/session")).GetProperty("needsFirstUser").GetBoolean());
        await SetUp();
        var second = await Send(HttpMethod.Post, "/setup/user", new { email = "eve@example.com", name = "Eve", password = Password }, Client());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Signs_in_with_the_right_password_only()
    {
        await SetUp();
        var other = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/session", new { email = "ann@example.com", password = "wrong" }, other)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/session", new { email = "nobody@example.com", password = Password }, other)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/session", new { email = "ANN@example.com", password = Password }, other)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_other_sessions()
    {
        await SetUp();
        var other = Client();
        await Send(HttpMethod.Post, "/session", new { email = "ann@example.com", password = Password }, other);
        await Ok(HttpMethod.Put, "/password", new { currentPassword = Password, newPassword = "battery staple" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/zones", Ct)).StatusCode);
        await Get("/zones");
    }

    [Fact]
    public async Task Slows_down_password_guessing()
    {
        await SetUp();
        HttpStatusCode last = 0;
        for (var i = 0; i < 12; i++) last = (await Send(HttpMethod.Post, "/session", new { email = "ann@example.com", password = "wrong" })).StatusCode;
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

        await Ok(HttpMethod.Put, "/zones", zones.EnumerateArray().Select(z => new { number = z.GetProperty("number").GetInt32(), name = "Bed " + z.GetProperty("number"), type = "Drip", inUse = true, defaultMinutes = 7, litresPerMinute = 12.5 }));
        await Ok(HttpMethod.Put, "/controller", new { address = "caddy" });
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
        await _app.Services.GetRequiredService<WateringService>().PollAsync(Ct);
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
        await _app.Services.GetRequiredService<WateringService>().PollAsync(Ct);
        Assert.False(_device.Enabled);
    }

    [Fact]
    public async Task Corrects_the_controllers_clock()
    {
        _device.ClockError = TimeSpan.FromDays(-51);
        await SetUp();
        await Ok(HttpMethod.Put, "/settings", new { units = "Imperial", clockFormat = "Hours12", timeZone = "America/New_York", maxRunMinutes = 45, keepControllerClockCorrect = true });
        await _app.Services.GetRequiredService<WateringService>().PollAsync(Ct);
        // The fake runs on UTC, and New York is four hours behind it in June.
        Assert.InRange(_device.ClockError.TotalHours, -4.01, -3.99);
        Assert.Equal("Imperial", (await Get("/settings")).GetProperty("units").GetString());
    }

    [Fact]
    public async Task Says_when_contact_is_lost()
    {
        await SetUp();
        _device.Down = true;
        Assert.Equal(HttpStatusCode.BadGateway, (await Send(HttpMethod.Post, "/runs", Run(1, 1))).StatusCode);
        Assert.Equal("Lost", (await Get("/status")).GetProperty("connection").GetString());
    }

    // ---- Zones one after another

    private Task StartSeveral(int restSeconds = 0) => Ok(HttpMethod.Post, "/runs",
        new { zones = new[] { new { zone = 5, minutes = 2 }, new { zone = 2, minutes = 1 }, new { zone = 3, minutes = 1 } }, restSeconds });

    [Fact]
    public async Task Waters_zones_in_the_order_given()
    {
        await SetUp();
        await StartSeveral();
        Assert.Equal(5, ActiveZone);
        await Pass(TimeSpan.FromSeconds(125));
        Assert.Equal(2, ActiveZone);
        await Pass(TimeSpan.FromSeconds(65));
        Assert.Equal(3, ActiveZone);
        await Pass(TimeSpan.FromSeconds(65));
        Assert.Null(ActiveZone);
        Assert.Null(Watering.Current.Sequence);
        var runs = (await Get("/history")).EnumerateArray().Reverse().ToList();
        Assert.Equal([5, 2, 3], runs.Select(r => r.GetProperty("zoneNumber").GetInt32()));
        Assert.All(runs, r => Assert.Equal(("Completed", "Ann"), (r.GetProperty("outcome").GetString(), r.GetProperty("startedBy").GetString())));
    }

    [Fact]
    public async Task Rests_between_zones_with_every_valve_closed()
    {
        await SetUp();
        await StartSeveral(restSeconds: 60);
        await Pass(TimeSpan.FromSeconds(140));
        Assert.False(_device.HasAnythingPending);
        Assert.Equal((SequenceState.Resting, 1), (Watering.Current.Sequence!.State, Watering.Current.Sequence.Index));
        await Pass(TimeSpan.FromSeconds(50));
        Assert.Equal(2, ActiveZone);
    }

    [Fact]
    public async Task Pauses_and_resumes_with_the_time_that_was_left()
    {
        await SetUp();
        await StartSeveral();
        await Pass(TimeSpan.FromSeconds(55));
        await Ok(HttpMethod.Post, "/runs/current/pause");
        await Pass(TimeSpan.FromMinutes(5));
        Assert.False(_device.HasAnythingPending);
        await Ok(HttpMethod.Post, "/runs/current/resume");
        Assert.Equal((5, 60), (ActiveZone, Watering.Current.Status!.Active!.PlannedSeconds));
    }

    [Fact]
    public async Task Goes_back_skips_and_adds_time()
    {
        await SetUp();
        await StartSeveral();
        await Ok(HttpMethod.Post, "/runs/current/skip");
        Assert.Equal(2, ActiveZone);
        await Ok(HttpMethod.Post, "/runs/current/go", new { index = 0 });
        Assert.Equal(5, ActiveZone);
        await Ok(HttpMethod.Post, "/runs/current/extend", new { minutes = 3 });
        Assert.Equal(300, Watering.Current.Status!.Active!.PlannedSeconds);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/runs/current/extend", new { minutes = 60 })).StatusCode);
        await Ok(HttpMethod.Post, "/runs/current/go", new { index = 2 });
        await Ok(HttpMethod.Post, "/runs/current/skip"); // past the last zone
        Assert.False(_device.HasAnythingPending);
        Assert.Null(Watering.Current.Sequence);
    }

    [Fact]
    public async Task Stops_for_good()
    {
        await SetUp();
        await StartSeveral(restSeconds: 30);
        await Ok(HttpMethod.Delete, "/runs/current");
        await Pass(TimeSpan.FromMinutes(5));
        Assert.Single((await Get("/history")).EnumerateArray());
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Gives_up_the_run_when_the_controller_is_switched_off_or_wet(bool wet)
    {
        await SetUp();
        await StartSeveral();
        if (wet) (_device.SensorInUse, _device.SensorWet) = (true, true);
        else _device.Enabled = false; // on the controller's own page
        await Pass(TimeSpan.FromSeconds(5));
        Assert.Null(Watering.Current.Sequence);
        Assert.False(_device.HasAnythingPending); // the controller would otherwise go on later
    }

    [Fact]
    public async Task Does_not_go_on_after_a_stop_elsewhere()
    {
        await SetUp();
        await StartSeveral();
        await Pass(TimeSpan.FromSeconds(20));
        _device.StopByHand();
        await Pass(TimeSpan.FromMinutes(4));
        Assert.Single((await Get("/history")).EnumerateArray());
    }

    [Theory, InlineData(3, 3), InlineData(40, null)]
    public async Task Goes_on_after_a_short_loss_of_contact_only(int minutes, int? zoneAfter)
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/runs", new { zones = new[] { new { zone = 1, minutes = 2 }, new { zone = 3, minutes = 10 } } });
        _device.Down = true;
        _time.Advance(TimeSpan.FromMinutes(minutes));
        await Watering.PollAsync(Ct);
        Assert.Equal("Lost", (await Get("/status")).GetProperty("connection").GetString());
        _device.Down = false;
        await Pass(TimeSpan.FromSeconds(5));
        Assert.Equal(zoneAfter, ActiveZone);
    }

    // ---- Accounts, dashboard and weather

    [Fact]
    public async Task Keeps_email_and_name_apart()
    {
        await SetUp();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/profile", new { email = "not an email", name = "Ann" })).StatusCode);
        await Ok(HttpMethod.Put, "/profile", new { email = "new@example.com", name = "Annie" });
        var user = (await Get("/session")).GetProperty("user");
        Assert.Equal(("new@example.com", "Annie"), (user.GetProperty("email").GetString(), user.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/users", new { email = "NEW@example.com", name = "Bo", password = Password })).StatusCode);
        await Ok(HttpMethod.Post, "/users", new { email = "bo@example.com", name = "Annie", password = Password }); // names may repeat
    }

    [Fact]
    public async Task Each_person_has_their_own_dashboard()
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/users", new { email = "bo@example.com", name = "Bo", password = Password });
        await Ok(HttpMethod.Put, "/dashboard", new { widgets = new[] { "wind", "live" } });
        Assert.Equal(["wind", "live"], (await Get("/dashboard")).GetProperty("widgets").EnumerateArray().Select(w => w.GetString()));
        await Ok(HttpMethod.Post, "/session", new { email = "bo@example.com", password = Password });
        Assert.Equal(JsonValueKind.Null, (await Get("/dashboard")).GetProperty("widgets").ValueKind);
    }

    [Fact]
    public async Task Shows_weather_once_there_is_a_place_and_keeps_the_last_report()
    {
        await SetUp();
        Assert.False((await Get("/weather")).GetProperty("hasLocation").GetBoolean());
        await Ok(HttpMethod.Put, "/location", new { latitude = 48.85, longitude = 2.35, name = "Paris", timeZone = "Europe/Paris" });
        Assert.Equal(18, (await Get("/weather")).GetProperty("current").GetProperty("wind").GetDouble());
        Assert.Equal("Europe/Paris", (await Get("/settings")).GetProperty("timeZone").GetString());
        _weather.Down = true;
        await _app.Services.GetRequiredService<WeatherService>().RefreshAsync(Ct);
        var after = await Get("/weather");
        Assert.NotNull(after.GetProperty("problem").GetString());
        Assert.Equal(18, after.GetProperty("current").GetProperty("wind").GetDouble());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/location", new { latitude = 95, longitude = 2 })).StatusCode);
    }

    [Fact]
    public async Task Never_sends_the_weather_key_back()
    {
        await SetUp();
        await Ok(HttpMethod.Put, "/weather-key", new { key = "secret-key" });
        var settings = await Get("/settings");
        Assert.True(settings.GetProperty("hasOpenWeatherKey").GetBoolean());
        Assert.DoesNotContain("secret-key", settings.ToString());
        Assert.Equal(HttpStatusCode.BadGateway, (await Send(HttpMethod.Put, "/weather-key", new { key = "bad" })).StatusCode);
    }

    [Fact]
    public async Task Saves_quick_starts()
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/quick-starts", new { name = "Beds", zones = new[] { new { zone = 2, minutes = 4 } } });
        var quick = Assert.Single((await Get("/quick-starts")).EnumerateArray());
        Assert.Equal(4, quick.GetProperty("zones")[0].GetProperty("minutes").GetInt32());
        await Ok(HttpMethod.Delete, $"/quick-starts/{quick.GetProperty("id").GetString()}");
        Assert.Empty((await Get("/quick-starts")).EnumerateArray());
    }

    [Fact]
    public async Task Changes_the_master_valve()
    {
        await SetUp();
        await Ok(HttpMethod.Put, "/controller/options", new { masterValve = false, rainSensor = false, rainSensorNormallyOpen = false });
        Assert.False(_device.MasterValve);
        Assert.False((await Get("/status")).GetProperty("health").GetProperty("options").GetProperty("masterValve").GetBoolean());
    }
}
