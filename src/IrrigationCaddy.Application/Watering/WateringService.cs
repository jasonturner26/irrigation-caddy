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
    IEnumerable<IControllerConnector> connectors,
    ISnapshotPublisher publisher,
    TimeProvider time,
    ILogger<WateringService> log) : IDisposable
{
    private static readonly TimeSpan ClockCheckInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan AllowedDrift = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly IReadOnlyList<IControllerConnector> _connectors = [.. connectors];
    private readonly RunTracker _tracker = new();
    private IIrrigationController? _controller;
    private bool _loaded;
    private string? _startedBy;
    private DateTime _nextClockCheck = DateTime.MinValue;

    public Snapshot Current { get; private set; } = new() { Connection = Connection.Connecting };
    public IReadOnlyList<IControllerConnector> Connectors => _connectors;

    private DateTime NowUtc => time.GetUtcNow().UtcDateTime;

    // ---- Connecting

    public async Task<ControllerInfo> TestAsync(string type, string? address, CancellationToken ct)
    {
        using var controller = Connect(type, address);
        return await controller.GetInfoAsync(ct);
    }

    /// <summary>Switches to a controller and brings in its zones. Names already given in the app are kept.</summary>
    public Task<ControllerInfo> UseControllerAsync(string type, string? address, CancellationToken ct) => Locked(async () =>
    {
        var controller = Connect(type, address);
        ControllerInfo info;
        try { info = await controller.GetInfoAsync(ct); }
        catch { controller.Dispose(); throw; }

        await using var scope = scopes.CreateAsyncScope();
        var zoneStore = scope.ServiceProvider.GetRequiredService<IZoneStore>();
        var existing = (await zoneStore.GetAllAsync(ct)).ToDictionary(z => z.Number);
        await zoneStore.ReplaceAllAsync([.. Enumerable.Range(1, info.ZoneCount).Select(n =>
            existing.GetValueOrDefault(n) ?? new Zone { Number = n, Name = ImportedName(info, n) })], ct);
        await scope.ServiceProvider.GetRequiredService<ISettingsStore>().UpdateAsync(s =>
        {
            s.ControllerType = type;
            s.ControllerAddress = address;
        }, ct);

        _controller?.Dispose();
        _controller = controller;
        _loaded = true;
        _startedBy = null;
        _nextClockCheck = DateTime.MinValue;
        await RefreshAsync(ct);
        return info;
    }, ct);

    private static string ImportedName(ControllerInfo info, int number)
    {
        var name = info.ZoneNames.ElementAtOrDefault(number - 1);
        if (string.IsNullOrWhiteSpace(name)) return $"Zone {number}";
        return name.Length > Zone.MaxNameLength ? name[..Zone.MaxNameLength] : name;
    }

    private IIrrigationController Connect(string type, string? address)
    {
        var connector = _connectors.FirstOrDefault(c => c.Type == type)
            ?? throw new WateringException("This kind of controller isn't supported.");
        if (connector.NeedsAddress && string.IsNullOrWhiteSpace(address))
            throw new WateringException("Enter the controller's address.");
        return connector.Connect(address);
    }

    // ---- Commands

    public Task StartAsync(IReadOnlyList<ZoneRun> zones, string userName, CancellationToken ct) => Command(async controller =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        var known = (await scope.ServiceProvider.GetRequiredService<IZoneStore>().GetAllAsync(ct)).ToDictionary(z => z.Number);

        if (settings.WinterMode) throw new WateringException("Winter mode is on. Turn it off before watering.");
        if (zones.Count == 0) throw new WateringException("Choose at least one zone.");
        if (zones.Select(z => z.Zone).Distinct().Count() != zones.Count) throw new WateringException("A zone is listed twice.");
        foreach (var run in zones)
        {
            if (!known.TryGetValue(run.Zone, out var zone)) throw new WateringException($"There is no zone {run.Zone}.");
            if (!zone.InUse) throw new WateringException($"{zone.Name} is marked as not in use.");
            if (run.Minutes < 1 || run.Minutes > settings.MaxRunMinutes)
                throw new WateringException($"{zone.Name} can run for 1 to {settings.MaxRunMinutes} minutes.");
        }

        var status = await controller.GetStatusAsync(ct);
        if (status.Active?.ProgramNumber is { } program)
            throw new WateringException($"The controller is running its own program {program}. Stop it first.");

        _startedBy = userName;
        try { await controller.StartAsync(zones, ct); }
        catch { _startedBy = null; throw; }
    }, ct);

    public Task SkipZoneAsync(CancellationToken ct) => Command(c => c.SkipZoneAsync(ct), ct);

    public Task StopAllAsync(CancellationToken ct) => Command(c => c.StopAllAsync(ct), ct);

    public Task SetEnabledAsync(bool enabled, CancellationToken ct) => Command(async controller =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct);
        if (enabled && settings.WinterMode) throw new WateringException("Winter mode is on. Turn it off first.");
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
        await Command(c => c.SetEnabledAsync(!on, ct), ct);
    }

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
                log.LogWarning("The controller was on during winter mode. Switching it off.");
                await _controller.SetEnabledAsync(false, ct);
                status = await _controller.GetStatusAsync(ct);
            }

            var changes = _tracker.Observe(status, NowUtc, _startedBy);
            if (status.Active is null) _startedBy = null;
            foreach (var run in changes.Started) await runs.AddAsync(run, ct);
            foreach (var run in changes.Ended) await runs.UpdateAsync(run, ct);

            await Show(new Snapshot
            {
                Connection = Connection.Connected,
                Status = status,
                WinterMode = settings.WinterMode,
                ReadAtUtc = NowUtc,
            }, ct);
            await CheckClockAsync(settings, ct);
        }
        catch (ControllerException e)
        {
            if (Current.Connection != Connection.Lost) log.LogWarning(e, "Lost contact with the controller");
            await Show(new Snapshot
            {
                Connection = Connection.Lost,
                ConnectionProblem = e.Message,
                WinterMode = settings.WinterMode,
            }, ct);
        }
    }

    private async Task LoadAsync(AppSettings settings, IRunStore runs, CancellationToken ct)
    {
        if (_loaded) return;
        if (settings.ControllerType is not null) _controller = Connect(settings.ControllerType, settings.ControllerAddress);
        _tracker.Resume(await runs.GetUnfinishedAsync(ct));
        _loaded = true;
    }

    private async Task CheckClockAsync(AppSettings settings, CancellationToken ct)
    {
        if (!settings.KeepControllerClockCorrect || _controller is not IHasClock clock || NowUtc < _nextClockCheck) return;
        _nextClockCheck = NowUtc + ClockCheckInterval;
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone);
            DateTime Local() => TimeZoneInfo.ConvertTimeFromUtc(NowUtc, zone);
            var drift = await clock.GetClockAsync(ct) - Local();
            if (drift.Duration() <= AllowedDrift) return;
            await clock.SetClockAsync(Local(), ct);
            log.LogInformation("Corrected the controller's clock, which was out by {Drift}", drift);
        }
        catch (Exception e) when (e is ControllerException or TimeZoneNotFoundException)
        {
            log.LogWarning(e, "Couldn't check the controller's clock");
        }
    }

    /// <summary>Forces a clock check at the next reading, for use after the time zone changes.</summary>
    public void CheckClockSoon() => _nextClockCheck = DateTime.MinValue;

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
