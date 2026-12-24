using System.Net;
using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class SoilTests
{
    private static readonly DateTime Now = new(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 7, 1);
    private static Zone Lawn(Func<ZoneGround, ZoneGround>? ground = null) => new() { Number = 1, Name = "Lawn", Type = ZoneType.Rotor, MillimetresPerHour = 12, Ground = (ground ?? (g => g))(new ZoneGround()) };

    private static SoilLedger Ledger(Zone zone, Func<int, double> rain, params (int DaysAgo, int Minutes)[] runs) => new(
        new AppSettings(), TimeZoneInfo.Utc, new Dictionary<int, Zone> { [1] = zone },
        [.. Enumerable.Range(1, 31).Select(d => new DailyWeather { Date = Today.AddDays(-d), Low = 10, High = 25, Rain = rain(d), Evapotranspiration = 5 })],
        [.. runs.Select(r => new WateringRun { ZoneNumber = 1, Source = RunSource.App, StartedAtUtc = Now.AddDays(-r.DaysAgo).AddHours(5), EndedAtUtc = Now.AddDays(-r.DaysAgo).AddHours(5).AddMinutes(r.Minutes), PlannedSeconds = r.Minutes * 60 })],
        null, Now);

    [Fact]
    public void Knows_figures_for_ground_and_plants()
    {
        // 15 cm of loam holds 24 mm for a lawn, which may use half. Rotors at 12 mm an hour never outrun loam.
        Assert.Equal(new SoilFigures(24, 12, 0.8, 0.75, null), SoilFigures.For(Lawn()));
        var clay = new Zone { Number = 1, Name = "Beds", Type = ZoneType.Spray, Ground = new ZoneGround { Plant = Plant.Flowers, Soil = SoilType.Clay, Slope = Slope.Steep, Sun = Sun.Shade } };
        Assert.Equal((3, 0.4), (SoilFigures.For(clay).PartMinutes, SoilFigures.For(clay).Need));
    }

    [Fact]
    public void Rain_and_watering_fill_the_soil_and_dry_days_empty_it()
    {
        // Full three days ago, then two dry days of 5 mm x 0.8.
        Assert.Equal(8, Ledger(Lawn(), d => d == 3 ? 60 : 0).Missing(1)!.Value, 1);
        Assert.Equal(0, Ledger(Lawn(), d => d == 1 ? 60 : 0).Missing(1)!.Value, 1);
        // 40 minutes at 12 mm an hour, of which three quarters arrive, is 6 mm.
        Assert.Equal(2, Ledger(Lawn(), d => d == 3 ? 60 : 0, (1, 40)).Missing(1)!.Value, 1);
        Assert.InRange(Ledger(Lawn(), _ => 0).Missing(1)!.Value, 22, 24); // never drier than dry
        var covered = Lawn();
        covered.Covered = true;
        Assert.InRange(Ledger(covered, _ => 60).Missing(1)!.Value, 22, 24);
    }

    [Fact]
    public void Goes_on_from_a_check_by_hand()
    {
        var zone = Lawn(g => g with { Reading = new SoilReading(Now.AddDays(-1), 1) });
        Assert.Equal(4, Ledger(zone, _ => 0).Missing(1)!.Value, 1);
    }

    [Fact]
    public void Waters_only_when_it_cannot_wait_for_the_next_chance()
    {
        var soil = Ledger(Lawn(), d => d == 3 ? 60 : 0); // 8 mm missing of the 12 it may miss, and 4 more by tomorrow
        Assert.Equal(0, soil.Minutes(1, 7, Now, Now.AddDays(1), 1, 60));
        Assert.Equal(53, soil.Minutes(1, 8, Now, Now.AddDays(1), 1, 60)); // 8 / 0.75 / 12 h
        Assert.Equal(27, soil.Minutes(1, 8, Now, Now.AddDays(1), 0.5, 60));
        Assert.Equal(47, soil.Minutes(1, 7, Now, Now.AddDays(3), 1, 60));
    }

    [Fact]
    public void Estimates_evapotranspiration_from_temperatures()
    {
        // An example of FAO 56 for 45° 43' N in July, 14.8 to 26.6 °C: 5.0 mm a day.
        Assert.InRange(SoilLedger.Hargreaves(14.8, 26.6, 45.72, 196), 4.6, 5.4);
        Assert.Equal(0, SoilLedger.Hargreaves(-20, -10, 80, 355), 2); // polar night
    }
}

/// <summary>Watering by need as it runs in the whole app. The clock starts on Monday 1 June 2026 at 12:00 UTC.</summary>
public sealed class ByNeedTests : AppTests
{
    private Task Tick() => _app.Services.GetRequiredService<ProgramService>().TickAsync(Ct);
    private Task Forecast() => _app.Services.GetRequiredService<WeatherService>().RefreshAsync(Ct);

    private async Task SetUpProgram(object more)
    {
        await SetUp();
        await Ok(HttpMethod.Put, "/zones", Enumerable.Range(1, 9).Select(n => new { number = n, name = $"Zone {n}", type = "Spray", inUse = n < 3, defaultMinutes = 10, ground = new { plant = "Lawn", soil = "Loam" } }));
        await Ok(HttpMethod.Put, "/location", new { latitude = 48.85, longitude = 2.35 });
        await Tick();
        await Ok(HttpMethod.Post, "/programs", more);
    }

    private static object Program(bool rehearsal = false) => new
    {
        name = "Lawns", kind = "ByNeed", days = Enum.GetNames<DayOfWeek>(), startTimes = new[] { "13:00:00" }, keepTryingUntil = "21:00:00", rehearsal, splitMinutes = -1, soakMinutes = 10,
        zones = new[] { new { zone = 1 }, new { zone = 2 } },
    };

    private async Task ToStart()
    {
        _time.Advance(TimeSpan.FromHours(1));
        await Watering.PollAsync(Ct);
        await Tick();
    }

    private async Task<(string? State, string? Reason)> LastRun()
    {
        var run = (await Get("/program-runs"))[0];
        return (run.GetProperty("state").GetString(), run.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Waters_dry_zones_in_parts_and_leaves_moist_ones()
    {
        await SetUpProgram(Program());
        await Ok(HttpMethod.Put, "/soil/1/reading", new { moisture = 0.3 });
        await Ok(HttpMethod.Put, "/soil/2/reading", new { moisture = 1.0 });
        var expected = (await Get("/upcoming"))[0].GetProperty("zones");
        Assert.Equal((1, 1), (expected.GetArrayLength(), expected[0].GetProperty("zone").GetInt32()));
        await ToStart();
        Assert.Equal(1, ActiveZone);
        // 40 mm an hour on flat loam runs off after 14 minutes, so the 34 minutes go in three parts.
        Assert.Equal([12, 11, 11], Watering.Current.Sequence!.Steps.Select(s => s.Minutes));
        Assert.Equal(expected[0].GetProperty("minutes").GetInt32(), Watering.Current.Sequence.Steps.Sum(s => s.Minutes));
    }

    [Fact]
    public async Task Does_nothing_while_the_soil_is_moist()
    {
        await SetUpProgram(Program());
        _weather.Change = h => h.StartUtc.Day == 31 ? h with { Rain = 5 } : h;
        await Forecast();
        Assert.Equal("The soil is moist enough", (await Get("/upcoming"))[0].GetProperty("reason").GetString());
        await ToStart();
        Assert.Equal(("Skipped", "The soil is moist enough"), await LastRun());
    }

    [Fact]
    public async Task A_rehearsal_only_notes_what_it_would_do()
    {
        await SetUpProgram(Program(rehearsal: true));
        await Ok(HttpMethod.Put, "/soil/1/reading", new { moisture = 0.3 });
        await Ok(HttpMethod.Put, "/soil/2/reading", new { moisture = 1.0 });
        await ToStart();
        Assert.Equal(("Rehearsed", "Would have watered Zone 1 for 34 min"), await LastRun());
        Assert.False(_device.HasAnythingPending);
    }

    [Fact]
    public async Task Seasonal_programs_and_saving_shrink_the_minutes()
    {
        await SetUpProgram(new { name = "Lawns", kind = "Minutes", seasonal = true, days = Enum.GetNames<DayOfWeek>(), startTimes = new[] { "13:00:00" }, keepTryingUntil = "21:00:00", zones = new[] { new { zone = 1, minutes = 20 } } });
        await Ok(HttpMethod.Put, "/rules", new { peakNeed = 9.6, waterPercent = 50 }); // the fake weather draws 4.8 mm a day
        Assert.Equal(5, (await Get("/upcoming"))[0].GetProperty("zones")[0].GetProperty("minutes").GetInt32());
        await ToStart();
        Assert.Equal(300, Watering.Current.Status!.Active!.PlannedSeconds);
    }

    [Fact]
    public async Task Shows_the_soil_and_keeps_a_reading_when_zones_are_saved()
    {
        await SetUpProgram(Program());
        await Ok(HttpMethod.Put, "/soil/1/reading", new { moisture = 0.8 });
        await Ok(HttpMethod.Put, "/zones", Enumerable.Range(1, 9).Select(n => new { number = n, name = $"Zone {n}", type = "Spray", inUse = n < 3, defaultMinutes = 10, ground = new { plant = "Trees" } }));
        var soil = await Get("/soil");
        Assert.Equal(2, soil.GetArrayLength());
        Assert.InRange(soil[0].GetProperty("moisture").GetDouble(), 0.79, 0.8);
        Assert.Equal(7, soil[0].GetProperty("ahead").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/soil/1/reading", new { moisture = 3 })).StatusCode);
    }
}
