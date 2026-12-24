using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure.Alerts;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class PlanningTests
{
    private static readonly TimeZoneInfo Denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
    private static DateTime Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);
    private static WateringProgram Daily(params TimeOnly[] times) => new() { Days = [.. Enum.GetValues<DayOfWeek>()], StartTimes = [.. times] };

    [Fact]
    public void Starts_follow_local_time_across_the_change_to_summer_time()
    {
        // On 8 March the clock in Denver goes from 2:00 to 3:00.
        var starts = Schedule.Starts(Daily(new(2, 30), new(6, 0)), Utc(3, 7, 7), Utc(3, 9, 13), Denver);
        Assert.Equal([Utc(3, 7, 9, 30), Utc(3, 7, 13), Utc(3, 8, 9, 30), Utc(3, 8, 12), Utc(3, 9, 8, 30), Utc(3, 9, 12)], starts);
    }

    [Fact]
    public void Dates_narrow_the_days()
    {
        var program = Daily(new TimeOnly(6, 0));
        (program.EveryNDays, program.CountFrom, program.Until) = (3, new(2026, 6, 1), new(2026, 6, 8));
        Assert.Equal([1, 4, 7], Schedule.Starts(program, Utc(5, 31, 23), Utc(6, 20, 0), TimeZoneInfo.Utc).Select(s => s.Day));
        program.PausedUntil = new(2026, 6, 5);
        Assert.Equal([7], Schedule.Starts(program, Utc(5, 31, 23), Utc(6, 20, 0), TimeZoneInfo.Utc).Select(s => s.Day));
    }

    [Fact]
    public void A_deadline_before_the_start_means_the_next_day()
    {
        var program = Daily(new TimeOnly(22, 0));
        program.KeepTryingUntil = new(6, 0);
        Assert.Equal(Utc(6, 2, 6), Schedule.GiveUpAt(program, Utc(6, 1, 22), TimeZoneInfo.Utc));
    }

    [Fact]
    public void Splits_runs_and_rests_only_as_long_as_soaking_needs()
    {
        var plan = RunPlan.Build([new RunZone(1, 20, 20), new RunZone(2, 5, 5)], splitMinutes: 10, soakMinutes: 30, restSeconds: 0, new RunOrigin(null));
        Assert.Equal([new ZoneRun(1, 10), new ZoneRun(2, 5), new ZoneRun(1, 10)], plan.Steps);
        Assert.Equal([0, 0, 25 * 60], plan.Rests);
    }

    [Fact]
    public void Knows_what_is_left_after_an_interruption()
    {
        List<RunZone> zones = [new(1, 20, 20), new(2, 5, 5)];
        var plan = RunPlan.Build(zones, 10, 0, 0, new RunOrigin(null));
        var after = RunPlan.After(zones, new SequenceResult(plan, SequenceEnd.Held, 2, 240));
        Assert.Equal([6.0, 0.0], after.Select(z => z.MinutesLeft));
    }

    [Fact]
    public void Makes_keys_that_browsers_accept()
    {
        var (publicKey, privateKey) = PushKeys.Create();
        Assert.Equal((87, 43), (publicKey.Length, privateKey.Length)); // 65 and 32 bytes
        using var sender = new Lib.Net.Http.WebPush.Authentication.VapidAuthentication(publicKey, privateKey) { Subject = "https://example.com" };
    }
}
