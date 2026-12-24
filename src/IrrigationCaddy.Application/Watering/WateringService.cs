using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Watering;

/// <summary>
/// Owns the connection to the controller. Every command and every status reading goes through here, one at
/// a time, so rules such as winter mode and the longest run can't be bypassed.
/// </summary>
public sealed class WateringService(
    IServiceScopeFactory scopes,
    IControllerFactory factory,
    ISnapshotPublisher publisher,
    TimeProvider time,
    ILogger<WateringService> log) : IDisposable
{
    public const int MaxRestSeconds = 60 * 60;
    private static readonly TimeSpan HealthCheckInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan AllowedDrift = TimeSpan.FromSeconds(30);
    /// <summary>A zone that ends earlier than this before its time was stopped by someone.</summary>
    private static readonly TimeSpan EndTolerance = TimeSpan.FromSeconds(8);
    /// <summary>How long the next zone may be overdue, for example while there is no contact.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LongestPause = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly RunTracker _tracker = new();
    private IIrrigationController? _controller;
    private Sequence? _sequence;
    private bool _loaded;
    private DateTime _nextHealthCheck = DateTime.MinValue;
    private ControllerHealth _health = new();

    public Snapshot Current { get; private set; } = new() { Connection = Connection.Connecting };
    public bool IsSimulator => factory.IsSimulator;

    /// <summary>Raised when a sequence ends, while the service is locked, so handlers must not call back into it.</summary>
    public event Action<SequenceResult>? Ended;

    private DateTime NowUtc => time.GetUtcNow().UtcDateTime;

    // ---- Connecting

    public async Task<ControllerInfo> TestAsync(string address, CancellationToken ct)
    {
        using var controller = Connect(address);
        return await controller.GetInfoAsync(ct);
    }

    /// <summary>Switches to a controller and brings in its zones. Names already given in the app are kept.</summary>
    public Task<ControllerInfo> UseControllerAsync(string address, CancellationToken ct) => Locked(async () =>
    {
        var controller = Connect(address);
        ControllerInfo info;
        try { info = await controller.GetInfoAsync(ct); }
        catch { controller.Dispose(); throw; }

        await using var scope = scopes.CreateAsyncScope();
        var zoneStore = scope.ServiceProvider.GetRequiredService<IZoneStore>();
        var existing = (await zoneStore.GetAllAsync(ct)).ToDictionary(z => z.Number);
        await zoneStore.ReplaceAllAsync([.. Enumerable.Range(1, info.ZoneCount).Select(n =>
            existing.GetValueOrDefault(n) ?? new Zone { Number = n, Name = ImportedName(info, n) })], ct);
        await scope.ServiceProvider.GetRequiredService<ISettingsStore>().UpdateAsync(s => s.ControllerAddress = address, ct);

        EndSequence(SequenceEnd.Interrupted);
        _controller?.Dispose();
        _controller = controller;
        _loaded = true;
        _health = new ControllerHealth();
        _nextHealthCheck = DateTime.MinValue;
        await RefreshAsync(ct);
        return info;
    }, ct);

    private static string ImportedName(ControllerInfo info, int number)
    {
        var name = info.ZoneNames.ElementAtOrDefault(number - 1);
        if (string.IsNullOrWhiteSpace(name)) return $"Zone {number}";
        return name.Length > Zone.MaxNameLength ? name[..Zone.MaxNameLength] : name;
    }

    private IIrrigationController Connect(string address) =>
        string.IsNullOrWhiteSpace(address) ? throw new WateringException("Enter the controller's address.") : factory.Connect(address);

    // ---- Commands

    /// <summary>Starts watering, in the order given. A run that someone started by hand is replaced; a program is not.</summary>
    public Task StartAsync(SequenceRequest request, CancellationToken ct) => Command(async controller =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        var known = (await scope.ServiceProvider.GetRequiredService<IZoneStore>().GetAllAsync(ct)).ToDictionary(z => z.Number);

        if (settings.WinterMode) throw new WateringException("Winter mode is on. Turn it off before watering.");
        if (request.Steps.Count == 0) throw new WateringException("Choose at least one zone.");
        if (request.StartAt < 0 || request.StartAt >= request.Steps.Count) throw new WateringException("There is no such zone in this run.");
        if (request.Rests.Any(r => r is < 0 or > MaxRestSeconds)) throw new WateringException("A rest can be up to 60 minutes.");
        foreach (var run in request.Steps)
        {
            if (!known.TryGetValue(run.Zone, out var zone)) throw new WateringException($"There is no zone {run.Zone}.");
            if (!zone.InUse) throw new WateringException($"{zone.Name} is marked as not in use.");
            if (run.Minutes < 1 || run.Minutes > settings.MaxRunMinutes)
                throw new WateringException($"{zone.Name} can run for 1 to {settings.MaxRunMinutes} minutes.");
        }

        if (_sequence?.Request.Origin.ProgramName is { } running) throw new WateringException($"The program {running} is watering. Stop it first.");
        var status = await controller.GetStatusAsync(ct);
        if (status.Active?.ProgramNumber is { } program)
            throw new WateringException($"The controller is running its own program {program}. Stop it first.");
        if (request.Origin.ProgramRunId is not null && (_sequence is not null || status.Active is not null))
            throw new WateringException("Something else is watering.");

        EndSequence(SequenceEnd.Replaced);
        var sequence = new Sequence(request);
        await WaterAsync(controller, sequence, sequence.Step.Minutes, ct);
        _sequence = sequence;
    }, ct);

    /// <summary>Ends the current zone and goes on with the next one, if any.</summary>
    public Task SkipZoneAsync(CancellationToken ct) => Command(async controller =>
    {
        if (_sequence is not { } sequence) await controller.SkipZoneAsync(ct);
        else if (sequence.IsLast && sequence.State != SequenceState.Resting) await StopAsync(controller, SequenceEnd.Completed, ct);
        else await GoAsync(controller, sequence, sequence.State == SequenceState.Resting ? sequence.Index : sequence.Index + 1, ct);
    }, ct);

    /// <summary>Goes to any zone of the run and waters it from the start.</summary>
    public Task GoToAsync(int index, CancellationToken ct) => Command(async controller =>
    {
        var sequence = RequireSequence();
        if (index < 0 || index >= sequence.Request.Steps.Count) throw new WateringException("There is no such zone in this run.");
        await GoAsync(controller, sequence, index, ct);
    }, ct);

    public Task PauseAsync(CancellationToken ct) => Command(async controller =>
    {
        var sequence = RequireSequence();
        if (sequence.State == SequenceState.Paused) return;
        var left = sequence.State == SequenceState.Resting ? sequence.Step.Minutes * 60
            : (await controller.GetStatusAsync(ct)).Active?.SecondsLeft ?? 0;
        await controller.StopAllAsync(ct);
        sequence.PausedSeconds = left;
        sequence.State = SequenceState.Paused;
        sequence.DueUtc = NowUtc + LongestPause;
    }, ct);

    public Task ResumeAsync(CancellationToken ct) => Command(async controller =>
    {
        var sequence = RequireSequence();
        if (sequence.State == SequenceState.Paused) await WaterAsync(controller, sequence, WholeMinutes(sequence.PausedSeconds), ct);
    }, ct);

    /// <summary>Lengthens the current zone. The controller counts whole minutes, so the new time is rounded to one.</summary>
    public Task ExtendAsync(int minutes, CancellationToken ct) => Command(async controller =>
    {
        var sequence = RequireSequence();
        if (sequence.State != SequenceState.Watering) throw new WateringException("No zone is watering now.");
        await using var scope = scopes.CreateAsyncScope();
        var max = (await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct)).MaxRunMinutes;
        var left = (await controller.GetStatusAsync(ct)).Active?.SecondsLeft ?? 0;
        var wanted = WholeMinutes(left) + minutes;
        if (minutes < 1 || wanted > max) throw new WateringException($"A zone can run for at most {max} minutes.");
        await WaterAsync(controller, sequence, wanted, ct);
    }, ct);

    /// <summary>Stops the program for now, because its weather has turned. Does nothing if something else is watering.</summary>
    public Task HoldAsync(Guid programRunId, CancellationToken ct) => Command(async controller =>
    {
        if (_sequence?.Request.Origin.ProgramRunId == programRunId) await StopAsync(controller, SequenceEnd.Held, ct);
    }, ct);

    public Task StopAllAsync(CancellationToken ct) => Command(c => StopAsync(c, SequenceEnd.Stopped, ct), ct);

    public Task SetEnabledAsync(bool enabled, CancellationToken ct) => Command(async controller =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        if (enabled && settings.WinterMode) throw new WateringException("Winter mode is on. Turn it off first.");
        if (!enabled) EndSequence(SequenceEnd.Stopped);
        await controller.SetEnabledAsync(enabled, ct);
    }, ct);

    /// <summary>
    /// Saved before the controller is told, so that it holds even if the controller can't be reached now:
    /// every later status reading applies it again.
    /// </summary>
    public async Task SetWinterModeAsync(bool on, CancellationToken ct)
    {
        await using (var scope = scopes.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISettingsStore>().UpdateAsync(s => s.WinterMode = on, ct);
        await Command(c =>
        {
            if (on) EndSequence(SequenceEnd.Stopped);
            return c.SetEnabledAsync(!on, ct);
        }, ct);
    }

    public Task SetOptionsAsync(ControllerOptions options, CancellationToken ct) => Command(async controller =>
    {
        if (controller is not IHasOptions store) throw new WateringException("This controller has no such settings.");
        await store.SetOptionsAsync(options, ct);
        _health = _health with { Options = options };
    }, ct);

    // ---- The sequence

    private Sequence RequireSequence() => _sequence ?? throw new WateringException("Nothing is watering from this app.");

    private static int WholeMinutes(int seconds) => Math.Max(1, (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero));

    private async Task WaterAsync(IIrrigationController controller, Sequence sequence, int minutes, CancellationToken ct)
    {
        await controller.StartAsync([new ZoneRun(sequence.Step.Zone, minutes)], ct);
        sequence.State = SequenceState.Watering;
        sequence.Minutes = minutes;
        sequence.DueUtc = NowUtc.AddMinutes(minutes);
    }

    private async Task GoAsync(IIrrigationController controller, Sequence sequence, int index, CancellationToken ct)
    {
        var before = sequence.Index;
        sequence.Index = index;
        try { await WaterAsync(controller, sequence, sequence.Step.Minutes, ct); }
        catch { sequence.Index = before; throw; }
    }

    private async Task StopAsync(IIrrigationController controller, SequenceEnd why, CancellationToken ct)
    {
        EndSequence(why); // first, so that no further zone starts even if the controller can't be reached
        await controller.StopAllAsync(ct);
    }

    private void EndSequence(SequenceEnd why)
    {
        if (_sequence is not { } sequence) return;
        _sequence = null;
        log.LogInformation("Run ended: {Why}", why);
        Ended?.Invoke(new SequenceResult(sequence.Request, why, sequence.Index, sequence.State switch
        {
            SequenceState.Resting => 0,
            SequenceState.Paused => Math.Max(0, sequence.Step.Minutes * 60 - sequence.PausedSeconds),
            _ => (int)Math.Clamp((NowUtc - (sequence.DueUtc - TimeSpan.FromMinutes(sequence.Minutes))).TotalSeconds, 0, sequence.Minutes * 60),
        }));
    }

    /// <summary>Compares the sequence with what the controller is doing, and starts the next zone when it is time.</summary>
    /// <returns>True if the controller was given a command.</returns>
    private async Task<bool> AdvanceAsync(IIrrigationController controller, ControllerStatus status, CancellationToken ct)
    {
        if (_sequence is not { } sequence) return false;
        if (!status.Enabled || status.RainSensorWet)
        {
            EndSequence(SequenceEnd.Interrupted);
            await controller.StopAllAsync(ct); // the controller would otherwise go on by itself later
            return true;
        }

        var ours = status.Active is { ProgramNumber: null } a && a.Zone == sequence.Step.Zone ? status.Active : null;
        switch (sequence.State)
        {
            case SequenceState.Paused:
                if (status.Active is not null || NowUtc >= sequence.DueUtc) EndSequence(SequenceEnd.Interrupted);
                return false;

            case SequenceState.Watering when ours is not null:
                sequence.DueUtc = NowUtc.AddSeconds(ours.SecondsLeft);
                return false;

            case SequenceState.Watering:
                // The controller shows one of its own programs and a manual run in turns.
                if (status.Active?.ProgramNumber is not null && NowUtc < sequence.DueUtc) return false;
                if (status.Active is not null || NowUtc < sequence.DueUtc - EndTolerance) { EndSequence(SequenceEnd.Interrupted); return false; }
                if (sequence.IsLast) { EndSequence(SequenceEnd.Completed); return false; }
                sequence.Index++;
                sequence.State = SequenceState.Resting;
                sequence.DueUtc = sequence.DueUtc.AddSeconds(sequence.Rest);
                goto case SequenceState.Resting;

            case SequenceState.Resting:
                if (ours is not null) // an earlier attempt worked after all
                {
                    sequence.State = SequenceState.Watering;
                    sequence.DueUtc = NowUtc.AddSeconds(ours.SecondsLeft);
                    return false;
                }
                if (status.Active is not null) { EndSequence(SequenceEnd.Interrupted); return false; }
                if (NowUtc < sequence.DueUtc) return false;
                if (NowUtc > sequence.DueUtc + GiveUpAfter) { EndSequence(SequenceEnd.Failed); return false; }
                try { await WaterAsync(controller, sequence, sequence.Step.Minutes, ct); }
                catch (ControllerException e) when (e.Problem == ControllerProblem.Unreachable) { throw; } // tried again at the next reading
                catch (ControllerException e)
                {
                    log.LogWarning(e, "The next zone didn't start");
                    EndSequence(SequenceEnd.Failed);
                }
                return true;
        }
        return false;
    }

    private SequenceView? View() => _sequence is not { } s ? null : new SequenceView(s.Request.Steps, s.Index, s.State, s.Rest,
        s.State == SequenceState.Paused ? s.PausedSeconds : (int)Math.Max(0, Math.Ceiling((s.DueUtc - NowUtc).TotalSeconds)),
        s.Request.Origin.StartedBy, s.Request.Origin.ProgramName);

    // ---- The controller's own programs

    public Task<IReadOnlyList<ControllerProgram>?> GetProgramsAsync(CancellationToken ct) => Locked<IReadOnlyList<ControllerProgram>?>(async () =>
    {
        if (await RequireController(ct) is not IStoresPrograms store) return null;
        var programs = new List<ControllerProgram>();
        for (var n = 1; n <= store.ProgramCount; n++) programs.Add(await store.GetProgramAsync(n, ct));
        return programs;
    }, ct);

    public Task SaveProgramAsync(ControllerProgram program, CancellationToken ct) => Command(async controller =>
    {
        if (controller is not IStoresPrograms store) throw new WateringException("This controller can't store programs.");
        if (program.Number < 1 || program.Number > store.ProgramCount) throw new WateringException("There is no such program.");
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        var zones = await scope.ServiceProvider.GetRequiredService<IZoneStore>().GetAllAsync(ct);
        if (program.Validate(zones.Count, settings.MaxRunMinutes) is { } problem) throw new WateringException(problem);
        await store.SaveProgramAsync(program, ct);
    }, ct);

    // ---- Watching

    /// <summary>Reads the controller once and returns how long to wait before the next reading.</summary>
    public async Task<TimeSpan> PollAsync(CancellationToken ct)
    {
        await Locked(async () => { await RefreshAsync(ct); return 0; }, ct);
        return Current switch
        {
            { Connection: Connection.Connected, Sequence: { State: not SequenceState.Paused } s } => TimeSpan.FromSeconds(Math.Clamp(s.SecondsLeft + 0.3, 0.5, 3)),
            { Connection: Connection.Connected, Status.Active: not null } => TimeSpan.FromSeconds(3),
            { Connection: Connection.Connected } => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromSeconds(15),
        };
    }

    private async Task RefreshAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        var runs = scope.ServiceProvider.GetRequiredService<IRunStore>();
        await LoadAsync(settings, runs, ct);

        if (_controller is null)
        {
            await Show(new Snapshot { Connection = Connection.NotSetUp, WinterMode = settings.WinterMode }, ct);
            return;
        }

        try
        {
            var status = await _controller.GetStatusAsync(ct);
            if (settings.WinterMode && status.Enabled)
            {
                EndSequence(SequenceEnd.Stopped);
                log.LogWarning("The controller was on during winter mode. Switching it off.");
                await _controller.SetEnabledAsync(false, ct);
                status = await _controller.GetStatusAsync(ct);
            }

            await RecordAsync(runs, status, ct);
            if (await AdvanceAsync(_controller, status, ct))
            {
                status = await _controller.GetStatusAsync(ct);
                await RecordAsync(runs, status, ct);
            }

            _health = _health with { LastContactUtc = NowUtc };
            await CheckHealthAsync(settings, ct);
            await Show(new Snapshot
            {
                Connection = Connection.Connected,
                Status = status,
                Sequence = View(),
                WinterMode = settings.WinterMode,
                ReadAtUtc = NowUtc,
                Health = _health,
            }, ct);
        }
        catch (ControllerException e)
        {
            if (Current.Connection != Connection.Lost) log.LogWarning(e, "Lost contact with the controller");
            await Show(new Snapshot
            {
                Connection = Connection.Lost,
                ConnectionProblem = e.Message,
                Sequence = View(),
                WinterMode = settings.WinterMode,
                Health = _health,
            }, ct);
        }
    }

    private async Task LoadAsync(AppSettings settings, IRunStore runs, CancellationToken ct)
    {
        if (_loaded) return;
        if (settings.ControllerAddress is { } address) _controller = Connect(address);
        _tracker.Resume(await runs.GetUnfinishedAsync(ct));
        _loaded = true;
    }

    private async Task RecordAsync(IRunStore runs, ControllerStatus status, CancellationToken ct)
    {
        var changes = _tracker.Observe(status, NowUtc, _sequence?.Request.Origin);
        foreach (var run in changes.Started) await runs.AddAsync(run, ct);
        foreach (var run in changes.Ended) await runs.UpdateAsync(run, ct);
    }

    /// <summary>Reads the wiring options and the clock now and then, and corrects the clock if that is wanted.</summary>
    private async Task CheckHealthAsync(AppSettings settings, CancellationToken ct)
    {
        if (NowUtc < _nextHealthCheck) return;
        _nextHealthCheck = NowUtc + HealthCheckInterval;
        try
        {
            _health = _health with { CheckedAtUtc = NowUtc };
            if (_controller is IHasOptions store) _health = _health with { Options = await store.GetOptionsAsync(ct) };
            if (_controller is not IHasClock clock) return;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone);
            DateTime Local() => TimeZoneInfo.ConvertTimeFromUtc(NowUtc, zone);
            var drift = await clock.GetClockAsync(ct) - Local();
            _health = _health with { ClockErrorSeconds = (int)Math.Clamp(drift.TotalSeconds, int.MinValue, int.MaxValue) };
            if (!settings.KeepControllerClockCorrect || drift.Duration() <= AllowedDrift) return;
            await clock.SetClockAsync(Local(), ct);
            _health = _health with { ClockErrorSeconds = 0 };
            log.LogInformation("Corrected the controller's clock, which was out by {Drift}", drift);
        }
        catch (Exception e) when (e is ControllerException or TimeZoneNotFoundException)
        {
            log.LogWarning(e, "Couldn't check the controller's settings and clock");
        }
    }

    /// <summary>Forces a check at the next reading, for use after the time zone changes.</summary>
    public void CheckHealthSoon() => _nextHealthCheck = DateTime.MinValue;

    // ---- Plumbing

    private async Task Show(Snapshot snapshot, CancellationToken ct)
    {
        Current = snapshot;
        await publisher.PublishAsync(snapshot, ct);
    }

    private async Task<IIrrigationController> RequireController(CancellationToken ct)
    {
        if (!_loaded) await RefreshAsync(ct);
        return _controller ?? throw new WateringException("No controller has been set up yet.");
    }

    /// <summary>Runs a command, then refreshes the screens whether or not it worked.</summary>
    private Task Command(Func<IIrrigationController, Task> action, CancellationToken ct) => Locked(async () =>
    {
        var controller = await RequireController(ct);
        try { await action(controller); }
        finally { await RefreshAsync(CancellationToken.None); }
        return 0;
    }, ct);

    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try { return await action(); }
        finally { _lock.Release(); }
    }

    public void Dispose()
    {
        _controller?.Dispose();
        _lock.Dispose();
    }
}
