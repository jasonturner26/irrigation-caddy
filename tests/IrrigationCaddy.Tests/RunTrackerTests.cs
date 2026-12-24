using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class RunTrackerTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 6, 0, 0, DateTimeKind.Utc);
    private readonly RunTracker _tracker = new();
    private readonly List<WateringRun> _started = [];
    private readonly List<WateringRun> _ended = [];

    private void See(int second, int zone, int left, int planned = 60, int? program = null, string? by = "Ann") =>
        See(second, new ActiveZone(zone, left, planned, program), by);

    private void See(int second, ActiveZone? active, string? by = "Ann")
    {
        var changes = _tracker.Observe(new ControllerStatus { Enabled = true, Active = active }, T0.AddSeconds(second), by is null ? null : new RunOrigin(by));
        _started.AddRange(changes.Started);
        _ended.AddRange(changes.Ended);
    }

    [Fact]
    public void Records_a_run_that_finishes()
    {
        See(2, 1, 58);
        See(5, 1, 55);
        See(62, null);
        var run = Assert.Single(_ended);
        Assert.Equal((RunOutcome.Completed, RunSource.App, "Ann"), (run.Outcome, run.Source, run.StartedBy));
        Assert.Equal((T0, T0.AddSeconds(60)), (run.StartedAtUtc, run.EndedAtUtc));
    }

    [Fact]
    public void Records_a_run_that_is_stopped()
    {
        See(0, 1, 60);
        See(20, 1, 40);
        See(23, null);
        Assert.Equal(RunOutcome.Stopped, Assert.Single(_ended).Outcome);
    }

    [Fact]
    public void Follows_a_run_from_zone_to_zone()
    {
        See(0, 1, 60);
        See(59, 1, 1);
        See(62, 2, 58);
        See(121, null);
        Assert.Equal([1, 2], _ended.Select(r => r.ZoneNumber));
        Assert.All(_ended, r => Assert.Equal(RunOutcome.Completed, r.Outcome));
    }

    [Fact]
    public void Keeps_two_overlapping_runs_apart()
    {
        for (var s = 0; s < 60; s += 6)
        {
            See(s, 1, 600 - s, 600);
            See(s + 3, 6, 597 - s, 600, program: 3);
        }
        Assert.Equal(2, _started.Count);
        Assert.Empty(_ended);
        Assert.Equal([RunSource.App, RunSource.ControllerProgram], _started.Select(r => r.Source));
    }

    [Fact]
    public void Notices_the_same_zone_being_started_again()
    {
        See(0, 1, 60);
        See(27, 1, 33);
        See(30, 1, 60);
        Assert.Equal(2, _started.Count);
        Assert.Equal(RunOutcome.Stopped, Assert.Single(_ended).Outcome);
    }

    [Fact]
    public void Credits_runs_started_elsewhere_to_nobody()
    {
        See(0, 1, 60, by: null);
        Assert.Equal((RunSource.Elsewhere, null), (_started[0].Source, _started[0].StartedBy));
    }

    [Fact]
    public void Works_out_what_happened_while_the_app_was_down()
    {
        WateringRun Unfinished(int planned) => new() { ZoneNumber = 1, Source = RunSource.App, StartedAtUtc = T0, PlannedSeconds = planned };
        _tracker.Resume([Unfinished(60), Unfinished(7200)]);
        See(3600, null);
        Assert.Equal([RunOutcome.Completed, RunOutcome.Unknown], _ended.Select(r => r.Outcome));
        Assert.Equal(T0.AddSeconds(60), _ended[0].EndedAtUtc);
    }
}
