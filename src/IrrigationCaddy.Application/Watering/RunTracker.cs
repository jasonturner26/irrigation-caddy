using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Watering;

/// <summary>
/// Turns repeated status readings into a history of runs. Holds no clock and does no I/O.
/// </summary>
/// <remarks>
/// Some controllers can have a program and a manual run active together, and then report them in turns.
/// A run that drops out of view is therefore given <see cref="Grace"/> before it counts as over, unless
/// the controller says that nothing is running or that the same program has moved on.
/// </remarks>
public sealed class RunTracker
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(12);

    private sealed class Open(WateringRun run, int secondsLeft, DateTime seen)
    {
        public WateringRun Run { get; } = run;
        public int SecondsLeft { get; set; } = secondsLeft;
        public DateTime Seen { get; set; } = seen;
        public DateTime DueAt => Seen.AddSeconds(SecondsLeft);
    }

    private readonly List<Open> _open = [];

    public sealed record Changes(IReadOnlyList<WateringRun> Started, IReadOnlyList<WateringRun> Ended);

    /// <summary>Picks up runs that were unfinished when the app last stopped.</summary>
    public void Resume(IEnumerable<WateringRun> unfinished)
    {
        foreach (var run in unfinished) _open.Add(new Open(run, run.PlannedSeconds, run.StartedAtUtc));
    }

    /// <param name="origin">Who or what started the current manual run from this app, or null if it came from elsewhere.</param>
    public Changes Observe(ControllerStatus status, DateTime nowUtc, RunOrigin? origin)
    {
        var started = new List<WateringRun>();
        var ended = new List<WateringRun>();
        var active = status.Active;

        if (active is null)
        {
            foreach (var open in _open) ended.Add(Close(open, nowUtc));
            _open.Clear();
            return new Changes(started, ended);
        }

        var current = _open.FirstOrDefault(o => o.Run.ZoneNumber == active.Zone && o.Run.ProgramNumber == active.ProgramNumber);
        if (current is not null && nowUtc.AddSeconds(active.SecondsLeft) > current.DueAt + Tolerance) current = null; // restarted

        foreach (var open in _open.Where(o => o != current).ToList())
        {
            var sameProgram = open.Run.ProgramNumber == active.ProgramNumber;
            if (!sameProgram && nowUtc - open.Seen < Grace) continue;
            ended.Add(Close(open, nowUtc));
            _open.Remove(open);
        }

        if (current is not null)
        {
            current.SecondsLeft = active.SecondsLeft;
            current.Seen = nowUtc;
        }
        else
        {
            var run = new WateringRun
            {
                ZoneNumber = active.Zone,
                ProgramNumber = active.ProgramNumber,
                Source = active.ProgramNumber is not null ? RunSource.ControllerProgram
                    : origin is null ? RunSource.Elsewhere : origin.ProgramRunId is null ? RunSource.App : RunSource.Program,
                StartedBy = active.ProgramNumber is null ? origin?.StartedBy : null,
                ProgramName = active.ProgramNumber is null ? origin?.ProgramName : null,
                StartedAtUtc = nowUtc.AddSeconds(-Math.Max(0, active.PlannedSeconds - active.SecondsLeft)),
                PlannedSeconds = active.PlannedSeconds,
            };
            _open.Add(new Open(run, active.SecondsLeft, nowUtc));
            started.Add(run);
        }

        return new Changes(started, ended);
    }

    private static WateringRun Close(Open open, DateTime nowUtc)
    {
        var run = open.Run;
        if (open.DueAt <= nowUtc + Tolerance)
        {
            run.Outcome = RunOutcome.Completed;
            run.EndedAtUtc = open.DueAt < nowUtc ? open.DueAt : nowUtc;
        }
        else if (nowUtc - open.Seen <= Grace)
        {
            run.Outcome = RunOutcome.Stopped;
            run.EndedAtUtc = nowUtc;
        }
        else
        {
            // Lost sight of it, and it ended early at some point in between.
            run.Outcome = RunOutcome.Unknown;
            run.EndedAtUtc = nowUtc;
        }
        return run;
    }
}
