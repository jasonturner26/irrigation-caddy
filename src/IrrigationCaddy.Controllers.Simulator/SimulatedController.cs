using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Controllers.Simulator;

/// <summary>
/// A pretend controller for trying the app and for development. It stores programs but doesn't run them on
/// their schedule.
/// </summary>
public sealed class SimulatedController(TimeProvider time) : IIrrigationController, IStoresPrograms, IHasOptions
{
    private const int Zones = 8;
    private static readonly string[] Names = ["Front lawn", "Back lawn", "Side strip", "Roses", "Vegetables", "Hedge", "Trees", "Pots"];

    private readonly Lock _gate = new();
    private readonly List<(ZoneRun Run, DateTimeOffset Start)> _queue = [];
    private readonly ControllerProgram[] _programs = [.. Enumerable.Range(1, 3).Select(n => new ControllerProgram
    {
        Number = n, Enabled = n == 1, StartTimes = [new TimeOnly(6, 0)],
        Days = n == 1 ? [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday] : [], ZoneMinutes = n == 1 ? [15, 15, 0, 0, 10, 0, 0, 0] : new int[Zones],
    })];
    private bool _enabled = true;
    private ControllerOptions _options = new(MasterValve: true, RainSensor: false, RainSensorNormallyOpen: false);

    public int ProgramCount => _programs.Length;

    public Task<ControllerInfo> GetInfoAsync(CancellationToken ct = default) =>
        Task.FromResult(new ControllerInfo("Simulator", null, Zones, Names));

    public Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            DropFinished();
            var now = time.GetUtcNow();
            return Task.FromResult(new ControllerStatus
            {
                Enabled = _enabled,
                Active = _queue.Count == 0 ? null : new ActiveZone(_queue[0].Run.Zone,
                    (int)Math.Ceiling((_queue[0].Start.AddMinutes(_queue[0].Run.Minutes) - now).TotalSeconds), _queue[0].Run.Minutes * 60, null),
                Waiting = [.. _queue.Skip(1).Select(q => q.Run)],
            });
        }
    }

    public Task StartAsync(IReadOnlyList<ZoneRun> zones, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_enabled) throw new ControllerException(ControllerProblem.SwitchedOff, "The controller is switched off.");
            Queue(zones.OrderBy(z => z.Zone));
        }
        return Task.CompletedTask;
    }

    public Task SkipZoneAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            DropFinished();
            Queue([.. _queue.Skip(1).Select(q => q.Run)]);
        }
        return Task.CompletedTask;
    }

    public Task StopAllAsync(CancellationToken ct = default)
    {
        lock (_gate) _queue.Clear();
        return Task.CompletedTask;
    }

    public Task SetEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_enabled != enabled) _queue.Clear();
            _enabled = enabled;
        }
        return Task.CompletedTask;
    }

    public Task<ControllerProgram> GetProgramAsync(int number, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_programs[number - 1]);
    }

    public Task SaveProgramAsync(ControllerProgram program, CancellationToken ct = default)
    {
        lock (_gate) _programs[program.Number - 1] = program;
        return Task.CompletedTask;
    }

    public Task<ControllerOptions> GetOptionsAsync(CancellationToken ct = default) => Task.FromResult(_options);

    public Task SetOptionsAsync(ControllerOptions options, CancellationToken ct = default)
    {
        _options = options;
        return Task.CompletedTask;
    }

    private void Queue(IEnumerable<ZoneRun> zones)
    {
        var runs = zones.ToList();
        _queue.Clear();
        var start = time.GetUtcNow();
        foreach (var run in runs)
        {
            _queue.Add((run, start));
            start = start.AddMinutes(run.Minutes);
        }
    }

    private void DropFinished()
    {
        var now = time.GetUtcNow();
        _queue.RemoveAll(q => q.Start.AddMinutes(q.Run.Minutes) <= now);
    }

    public void Dispose() { }
}

public sealed class SimulatorFactory(TimeProvider time) : IControllerFactory
{
    // Kept for the life of the app, like a real controller, so reconnecting doesn't reset it.
    private readonly SimulatedController _controller = new(time);

    public bool IsSimulator => true;
    public IIrrigationController Connect(string address) => _controller;
}
