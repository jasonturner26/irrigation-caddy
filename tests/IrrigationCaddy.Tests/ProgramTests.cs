using System.Net;
using System.Text.Json;
using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>Programs as they run in the whole app. The clock starts on Monday 1 June 2026 at 12:00 UTC.</summary>
public sealed class ProgramTests : AppTests
{
    private const int Drip = 3;
    private static readonly string[] EveryDay = Enum.GetNames<DayOfWeek>();

    private ProgramService Programs => _app.Services.GetRequiredService<ProgramService>();
    private Task Tick() => Programs.TickAsync(Ct);
    private Task Forecast() => _app.Services.GetRequiredService<WeatherService>().RefreshAsync(Ct);

    /// <summary>Lets time pass with the programs checked every half minute.</summary>
    private async Task PassWithPrograms(TimeSpan time)
    {
        for (var end = _time.GetUtcNow() + time; _time.GetUtcNow() < end;)
        {
            await Pass(TimeSpan.FromSeconds(Math.Min(30, (end - _time.GetUtcNow()).TotalSeconds)));
            await Tick();
        }
    }

    /// <summary>Skips ahead without watching every second.</summary>
    private async Task Jump(TimeSpan time)
    {
        _time.Advance(time);
        await Watering.PollAsync(Ct);
        await Tick();
    }

    private async Task SetUpWithWeather()
    {
        await SetUp();
        var zones = (await Get("/zones")).EnumerateArray().Select(z => z.GetProperty("number").GetInt32())
            .Select(n => new { number = n, name = $"Zone {n}", type = n == Drip ? "Drip" : "Spray", inUse = true, defaultMinutes = 10 });
        await Ok(HttpMethod.Put, "/zones", zones);
        await Ok(HttpMethod.Put, "/location", new { latitude = 48.85, longitude = 2.35, name = "Paris" });
        await Tick();
    }

    private static object Program(string start = "13:00:00", string until = "21:00:00", params (int Zone, int Minutes)[] zones) => new
    {
        name = "Morning", enabled = true, kind = "Minutes", days = EveryDay, parity = "Any", everyNDays = 0, startTimes = new[] { start }, keepTryingUntil = until, useWeather = true,
        zones = (zones.Length > 0 ? zones : [(1, 2), (Drip, 2)]).Select(z => new { zone = z.Zone, minutes = z.Minutes }),
    };

    private async Task<Guid> Add(object program) =>
        JsonSerializer.Deserialize<JsonElement>(await (await Send(HttpMethod.Post, "/programs", program)).Content.ReadAsStringAsync(Ct)).GetProperty("id").GetGuid();

    private async Task<JsonElement> LastRun() => (await Get("/program-runs"))[0];
    private static string State(JsonElement run) => run.GetProperty("state").GetString()!;
    private static string? Reason(JsonElement run) => run.GetProperty("reason").GetString();

    private DateTime At(int hour) => _time.GetUtcNow().UtcDateTime.Date.AddHours(hour);

    [Fact]
    public async Task Waters_at_its_time_and_records_it()
    {
        await SetUpWithWeather();
        await Add(Program());
        await Jump(TimeSpan.FromMinutes(59));
        Assert.Null(ActiveZone);
        await Jump(TimeSpan.FromMinutes(1));
        Assert.Equal(1, ActiveZone);
        Assert.Equal("Running", State(await LastRun()));
        await PassWithPrograms(TimeSpan.FromMinutes(5));
        Assert.Equal(("Done", null), (State(await LastRun()), Reason(await LastRun())));
        Assert.All((await Get("/history")).EnumerateArray(), r => Assert.Equal(("Program", "Morning"), (r.GetProperty("source").GetString(), r.GetProperty("programName").GetString())));
        await PassWithPrograms(TimeSpan.FromMinutes(5));
        Assert.Single((await Get("/program-runs")).EnumerateArray()); // once is enough
    }

    [Fact]
    public async Task In_wind_waters_drip_first_and_the_rest_when_it_is_calm()
    {
        await SetUpWithWeather();
        await Add(Program());
        _weather.Current = _weather.Current with { Wind = 45 };
        _weather.Change = h => h.StartUtc.Hour is 12 or 13 or 14 ? h with { Wind = 45 } : h;
        await Forecast();
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal(Drip, ActiveZone);
        await PassWithPrograms(TimeSpan.FromMinutes(4));
        Assert.Null(ActiveZone);
        var waiting = await LastRun();
        Assert.Equal("Waiting", State(waiting));
        Assert.Equal("Wind of 45 km/h. It should be calmer from about 15:00", Reason(waiting));

        await Ok(HttpMethod.Put, "/alerts", new { kinds = new[] { "ProgramWaiting" } });
        _weather.Current = _weather.Current with { Wind = 10 };
        await Jump(At(15) - _time.GetUtcNow().UtcDateTime);
        await Forecast();
        await Tick();
        Assert.Equal(1, ActiveZone);
        await PassWithPrograms(TimeSpan.FromMinutes(4));
        Assert.Equal("Done", State(await LastRun()));
    }

    [Fact]
    public async Task Gives_up_at_its_deadline_if_the_wind_stays()
    {
        await SetUpWithWeather();
        await Add(Program(until: "14:00:00", zones: (1, 5)));
        _weather.Current = _weather.Current with { Wind = 45 };
        _weather.Change = h => h with { Wind = 45 };
        await Forecast();
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal("Waiting", State(await LastRun()));
        await Forecast();
        await Jump(TimeSpan.FromHours(1));
        var run = await LastRun();
        Assert.Equal("Skipped", State(run));
        Assert.StartsWith("Gave up at 14:00. Wind of 45 km/h", Reason(run));
        Assert.False(_device.HasAnythingPending);
        var saved = (await Get("/reports?from=2026-06-01&to=2026-06-01")).GetProperty("saved");
        Assert.Equal((1, 5.0), (saved.GetProperty("programRuns").GetInt32(), saved.GetProperty("minutes").GetDouble()));
        Assert.Contains("Wind", (await _alerts.WaitForAsync(AlertKind.ProgramSkipped)).Text);
    }

    [Fact]
    public async Task Breaks_off_when_the_wind_gets_up_and_waters_what_is_left_later()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 10)));
        await Jump(TimeSpan.FromHours(1));
        await PassWithPrograms(TimeSpan.FromMinutes(4));
        _weather.Current = _weather.Current with { Wind = 28 }; // over the limit, but within the leeway
        await Forecast();
        await Tick();
        Assert.Equal(1, ActiveZone);
        _weather.Current = _weather.Current with { Wind = 50 };
        await Forecast();
        await Tick();
        await Tick();
        Assert.False(_device.HasAnythingPending);
        var run = await LastRun();
        Assert.Equal("Waiting", State(run));
        Assert.InRange(run.GetProperty("zones")[0].GetProperty("minutesLeft").GetDouble(), 5.5, 6.1);
        _weather.Current = _weather.Current with { Wind = 5 };
        await Forecast();
        await Tick();
        Assert.Equal(360, Watering.Current.Status!.Active!.PlannedSeconds);
    }

    [Fact]
    public async Task Skips_after_rain_but_not_covered_zones()
    {
        await SetUpWithWeather();
        await Ok(HttpMethod.Put, "/zones", Enumerable.Range(1, 9).Select(n => new { number = n, name = $"Zone {n}", type = "Spray", inUse = true, defaultMinutes = 10, covered = n == 2 }));
        await Add(Program(zones: [(1, 3), (2, 3)]));
        _weather.Change = h => h.StartUtc == At(8) ? h with { Rain = 9 } : h;
        await Forecast();
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal(2, ActiveZone);
        await PassWithPrograms(TimeSpan.FromMinutes(4));
        var run = await LastRun();
        Assert.Equal("Done", State(run));
        Assert.Equal("9 mm of rain in the last 24 hours", run.GetProperty("zones")[0].GetProperty("note").GetString());
    }

    [Theory, InlineData("coming"), InlineData("frost")]
    public async Task Skips_for_coming_rain_and_frost(string what)
    {
        await SetUpWithWeather();
        await Add(Program());
        _weather.Change = h => h.StartUtc != At(17) ? h : what == "frost" ? h with { Temperature = 0 } : h with { Rain = 12, RainChance = 80 };
        await Forecast();
        var next = (await Get("/upcoming"))[0];
        Assert.Equal("Skips", next.GetProperty("outlook").GetString());
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal("Skipped", State(await LastRun()));
        Assert.Equal(next.GetProperty("reason").GetString(), Reason(await LastRun()));
        Assert.Null(ActiveZone);
    }

    [Fact]
    public async Task Waters_as_usual_and_says_so_without_weather()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 2)));
        _weather.Down = true;
        await Jump(TimeSpan.FromHours(24)); // the last report is too old to go by
        Assert.Equal("Skipped", State(await LastRun())); // yesterday's was missed, and today's comes an hour later
        await Jump(At(13) - _time.GetUtcNow().UtcDateTime);
        await PassWithPrograms(TimeSpan.FromMinutes(3));
        Assert.Equal(("Done", "No recent weather, so it ran as usual"), (State(await LastRun()), Reason(await LastRun())));
    }

    [Fact]
    public async Task Does_not_make_up_for_starts_while_the_app_was_off()
    {
        await SetUpWithWeather();
        await Add(Program());
        await Jump(TimeSpan.FromHours(3));
        Assert.Null(ActiveZone);
        Assert.Equal(("Skipped", "The app was off at the time"), (State(await LastRun()), Reason(await LastRun())));
    }

    [Fact]
    public async Task Programs_wait_for_each_other()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 2)));
        await Add(Program(zones: (2, 2)));
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal(["Running", "Waiting"], (await Get("/program-runs")).EnumerateArray().Select(State).Order());
        await PassWithPrograms(TimeSpan.FromMinutes(6));
        Assert.All((await Get("/program-runs")).EnumerateArray(), r => Assert.Equal("Done", State(r)));
        Assert.Equal(2, (await Get("/history")).GetArrayLength());
    }

    [Fact]
    public async Task Waits_while_the_controller_is_away_and_warns_once()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 2)));
        _device.Down = true;
        await Jump(TimeSpan.FromHours(1));
        await Tick();
        Assert.Equal(("Waiting", "There is no contact with the controller"), (State(await LastRun()), Reason(await LastRun())));
        await _alerts.WaitForAsync(AlertKind.Problem);
        _device.Down = false;
        await Jump(TimeSpan.FromMinutes(1));
        Assert.Equal(1, ActiveZone);
        Assert.InRange(_alerts.Sent.Count(a => a.Alert.Kind == AlertKind.Problem), 1, 2); // lost, then back
    }

    [Fact]
    public async Task Keeps_to_local_watering_rules()
    {
        await SetUpWithWeather();
        await Ok(HttpMethod.Put, "/rules", new { windLimit = 25, notFrom = "10:00:00", notUntil = "18:00:00" });
        await Add(Program(zones: (1, 2)));
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal("Waiting", State(await LastRun()));
        await Jump(TimeSpan.FromHours(5));
        Assert.Equal(1, ActiveZone);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/rules", new { notFrom = "10:00:00" })).StatusCode);
    }

    [Fact]
    public async Task Skips_one_start_and_brings_it_back()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 2)));
        var next = (await Get("/upcoming"))[0];
        var start = new { programId = next.GetProperty("programId").GetGuid(), plannedAtUtc = next.GetProperty("plannedAtUtc").GetDateTime() };
        await Ok(HttpMethod.Post, "/upcoming/skip", start);
        Assert.True((await Get("/upcoming"))[0].GetProperty("skipped").GetBoolean());
        await Ok(HttpMethod.Post, "/upcoming/unskip", start);
        Assert.False((await Get("/upcoming"))[0].GetProperty("skipped").GetBoolean());
        await Ok(HttpMethod.Post, "/upcoming/skip", start);
        await Jump(TimeSpan.FromHours(1));
        Assert.Null(ActiveZone);
        Assert.Equal("Skipped by Ann", Reason(await LastRun()));
    }

    [Fact]
    public async Task Pausing_all_programs_holds_until_the_given_time()
    {
        await SetUpWithWeather();
        await Add(Program(zones: (1, 2)));
        await Ok(HttpMethod.Put, "/programs-pause", new { untilUtc = At(23) });
        Assert.Equal(At(13).AddDays(1), (await Get("/upcoming"))[0].GetProperty("plannedAtUtc").GetDateTime());
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal("Programs are paused", Reason(await LastRun()));
    }

    [Fact]
    public async Task Runs_a_program_by_hand_whatever_the_weather()
    {
        await SetUpWithWeather();
        var id = await Add(Program(zones: (1, 2)));
        _weather.Current = _weather.Current with { Wind = 80 };
        await Forecast();
        await Ok(HttpMethod.Post, $"/programs/{id}/run");
        Assert.Equal(1, ActiveZone);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/programs/{id}/run")).StatusCode);
        await Ok(HttpMethod.Delete, "/runs/current");
        await Tick();
        Assert.Equal(("Stopped", "Stopped by someone"), (State(await LastRun()), Reason(await LastRun())));
    }

    [Fact]
    public async Task A_weekly_target_counts_rain_and_earlier_watering()
    {
        await SetUpWithWeather();
        var program = new { name = "Weekly", kind = "WeeklyTarget", days = EveryDay, startTimes = new[] { "13:00:00" }, zones = new[] { new { zone = 1, weeklyMillimetres = 28 } }, keepTryingUntil = "21:00:00" };
        await Ok(HttpMethod.Put, "/rules", new { recentRain = (double?)null });
        await Add(program);
        await Jump(TimeSpan.FromHours(1));
        // Twice the daily share of 4 mm, since nothing fell this week, at 40 mm an hour.
        Assert.Equal(12, (await LastRun()).GetProperty("zones")[0].GetProperty("minutes").GetInt32());
        await PassWithPrograms(TimeSpan.FromMinutes(13));

        _weather.Change = h => h.StartUtc == At(8).AddDays(-1) ? h with { Rain = 20 } : h;
        await Jump(At(12).AddDays(1) - _time.GetUtcNow().UtcDateTime);
        await Forecast();
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal(("Skipped", "The week's water has been reached"), (State(await LastRun()), Reason(await LastRun())));
    }

    [Fact]
    public async Task Takes_over_the_controllers_programs()
    {
        await SetUpWithWeather();
        await _app.Services.GetRequiredService<Application.Watering.WateringService>().SaveProgramAsync(new ControllerProgram
        {
            Number = 2, Enabled = true, Days = [DayOfWeek.Monday, DayOfWeek.Friday], StartTimes = [new(5, 30)], ZoneMinutes = [10, 0, 0, 7, 0, 0, 0, 0, 0],
        }, Ct);
        await Ok(HttpMethod.Post, "/programs/import");
        var program = Assert.Single((await Get("/programs")).EnumerateArray());
        Assert.Equal(("Program 2", 2, true), (program.GetProperty("name").GetString(), program.GetProperty("zones").GetArrayLength(), program.GetProperty("enabled").GetBoolean()));
        Assert.All((await Get("/controller/programs")).EnumerateArray(), p => Assert.False(p.GetProperty("enabled").GetBoolean()));
    }

    [Fact]
    public async Task Sends_alerts_only_to_those_who_want_them_and_keeps_secrets()
    {
        await SetUpWithWeather();
        await Ok(HttpMethod.Put, "/alerts", new { kinds = new[] { "ProgramStarted" }, ntfyTopic = "garden-x7Kq2", byEmail = true });
        await Ok(HttpMethod.Put, "/alerts/delivery", new { mailHost = "smtp.example.com", mailPort = 587, mailUser = "a", mailPassword = "hush-hush", mailFrom = "a@example.com" });
        var alerts = await Get("/alerts");
        Assert.True(alerts.GetProperty("delivery").GetProperty("hasMailPassword").GetBoolean());
        Assert.DoesNotContain("hush-hush", alerts.ToString());
        await Ok(HttpMethod.Put, "/alerts/delivery", new { mailHost = "elsewhere.example.com", mailPort = 587, mailFrom = "a@example.com" });
        Assert.False((await Get("/alerts")).GetProperty("delivery").GetProperty("hasMailPassword").GetBoolean());

        await Add(Program(zones: (1, 1)));
        await Jump(TimeSpan.FromHours(1));
        Assert.Equal("Morning has started", (await _alerts.WaitForAsync(AlertKind.ProgramStarted)).Title);
        await PassWithPrograms(TimeSpan.FromMinutes(3));
        Assert.Single(_alerts.Sent);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/alerts", new { ntfyTopic = "short" })).StatusCode);
    }
}
