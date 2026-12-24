using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Domain;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>What the app relies on from the real controller and from the simulator alike.</summary>
public abstract class ControllerContract
{
    protected SkippingTime Time { get; } = new();
    protected abstract IIrrigationController Controller { get; }
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Describes_itself()
    {
        var info = await Controller.GetInfoAsync(Ct);
        Assert.NotEmpty(info.Model);
        Assert.True(info.ZoneCount > 0);
        Assert.Equal(info.ZoneCount, info.ZoneNames.Count);
    }

    [Fact]
    public async Task Runs_zones_one_after_another_and_ends_by_itself()
    {
        await Controller.StartAsync([new(2, 5), new(4, 3)], Ct);
        var status = await Controller.GetStatusAsync(Ct);
        Assert.Equal((2, 300), (status.Active!.Zone, status.Active.PlannedSeconds));
        Assert.Null(status.Active.ProgramNumber);
        Assert.Equal([new ZoneRun(4, 3)], status.Waiting);

        Time.Advance(TimeSpan.FromMinutes(6));
        status = await Controller.GetStatusAsync(Ct);
        Assert.Equal(4, status.Active!.Zone);
        Assert.Empty(status.Waiting);

        Time.Advance(TimeSpan.FromMinutes(3));
        Assert.Null((await Controller.GetStatusAsync(Ct)).Active);
    }

    [Fact]
    public async Task A_new_run_replaces_the_current_one()
    {
        await Controller.StartAsync([new(1, 10), new(2, 10)], Ct);
        await Controller.StartAsync([new(5, 2)], Ct);
        var status = await Controller.GetStatusAsync(Ct);
        Assert.Equal(5, status.Active!.Zone);
        Assert.Empty(status.Waiting);
    }

    [Fact]
    public async Task Skips_to_the_next_zone()
    {
        await Controller.StartAsync([new(1, 10), new(3, 10)], Ct);
        await Controller.SkipZoneAsync(Ct);
        Assert.Equal(3, (await Controller.GetStatusAsync(Ct)).Active!.Zone);
        await Controller.SkipZoneAsync(Ct);
        Assert.Null((await Controller.GetStatusAsync(Ct)).Active);
    }

    [Fact]
    public async Task Stops_everything()
    {
        await Controller.StartAsync([new(1, 10), new(3, 10)], Ct);
        await Controller.StopAllAsync(Ct);
        Assert.Null((await Controller.GetStatusAsync(Ct)).Active);
    }

    [Fact]
    public async Task Refuses_to_start_while_off_and_starts_nothing_later()
    {
        await Controller.SetEnabledAsync(false, Ct);
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.StartAsync([new(1, 10)], Ct));
        Assert.Equal(ControllerProblem.SwitchedOff, e.Problem);
        await Controller.SetEnabledAsync(true, Ct);
        var status = await Controller.GetStatusAsync(Ct);
        Assert.True(status.Enabled);
        Assert.Null(status.Active);
    }

    [Fact]
    public async Task Switching_off_and_on_never_resumes_watering()
    {
        await Controller.StartAsync([new(1, 30)], Ct);
        await Controller.SetEnabledAsync(false, Ct);
        Assert.False((await Controller.GetStatusAsync(Ct)).Enabled);
        await Controller.SetEnabledAsync(true, Ct);
        Assert.Null((await Controller.GetStatusAsync(Ct)).Active);
    }

    public static TheoryData<ControllerProgram> Programs()
    {
        ControllerProgram Make(DayParity parity, int every, bool on, DayOfWeek[] days, params TimeOnly[] starts) => new()
        {
            Number = 2,
            Enabled = on,
            Days = days,
            Parity = parity,
            EveryNDays = every,
            StartTimes = starts,
            ZoneMinutes = [0, 75, 5],
        };
        return
        [
            Make(DayParity.Any, 0, true, [DayOfWeek.Monday, DayOfWeek.Sunday], new TimeOnly(6, 0)),
            Make(DayParity.Odd, 0, true, [], new TimeOnly(0, 5), new TimeOnly(12, 30), new TimeOnly(23, 59)),
            Make(DayParity.Even, 0, false, [DayOfWeek.Friday], new TimeOnly(11, 0), new TimeOnly(13, 0), new TimeOnly(1, 0), new TimeOnly(2, 0), new TimeOnly(3, 0)),
            Make(DayParity.Any, 3, true, [], new TimeOnly(12, 0)),
        ];
    }

    [Theory, MemberData(nameof(Programs))]
    public async Task Stores_programs_exactly(ControllerProgram template)
    {
        if (Controller is not IStoresPrograms store) return;
        var zones = (await Controller.GetInfoAsync(Ct)).ZoneCount;
        var program = template with { ZoneMinutes = [.. template.ZoneMinutes, .. new int[zones - template.ZoneMinutes.Count]] };
        var other = await store.GetProgramAsync(1, Ct);
        await store.SaveProgramAsync(program, Ct);
        Assert.True((await store.GetProgramAsync(2, Ct)).SameAs(program));
        Assert.True((await store.GetProgramAsync(1, Ct)).SameAs(other));
    }
}
