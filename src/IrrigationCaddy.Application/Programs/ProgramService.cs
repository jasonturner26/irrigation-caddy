using System.Collections.Concurrent;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IrrigationCaddy.Application.Programs;

public enum Outlook { Runs, Waits, Skips, TooFarAhead }

public sealed record UpcomingRun(
    Guid ProgramId, string ProgramName, DateTime PlannedAtUtc, IReadOnlyList<ZoneRun> Zones, bool Skipped, Outlook Outlook, string? Reason);

/// <summary>
/// Starts programs when they are due and holds them back for weather, watering rules and other runs. Each
/// start becomes a <see cref="ProgramRun"/>, which records what happened and why.
/// </summary>
public sealed class ProgramService
{
    /// <summary>A start noticed later than this was missed while the app was off, and isn't made up for.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LookAhead = TimeSpan.FromMinutes(30);
    /// <summary>Slightly under a week, so that the same start a week ago no longer counts.</summary>
    private static readonly TimeSpan WeekSoFar = TimeSpan.FromDays(6.5);
    private static readonly TimeSpan QuietLoss = TimeSpan.FromMinutes(15);

    private readonly IServiceScopeFactory _scopes;
    private readonly WateringService _watering;
    private readonly WeatherService _weather;
    private readonly IAlertQueue _alerts;
    private readonly TimeProvider _time;
    private readonly ILogger<ProgramService> _log;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly ConcurrentQueue<SequenceResult> _ended = new();
    private bool _started;
    private bool _toldLost;

    public ProgramService(IServiceScopeFactory scopes, WateringService watering, WeatherService weather, IAlertQueue alerts, TimeProvider time, ILogger<ProgramService> log)
    {
        (_scopes, _watering, _weather, _alerts, _time, _log) = (scopes, watering, weather, alerts, time, log);
        watering.Ended += result =>
        {
            if (result.Request.Origin.ProgramRunId is null) return;
            _ended.Enqueue(result);
            Wake();
        };
    }

    private DateTime NowUtc => _time.GetUtcNow().UtcDateTime;

    private void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    /// <summary>Waits until there may be something to do.</summary>
    public async Task WaitAsync(CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await Task.WhenAny(_wake.WaitAsync(stop.Token), Task.Delay(TimeSpan.FromSeconds(20), _time, stop.Token));
        await stop.CancelAsync();
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>What a tick works with.</summary>
    private sealed record Scene(AppSettings Settings, TimeZoneInfo TimeZone, IReadOnlyDictionary<int, Zone> Zones, Words Words, WeatherReport? Report, DateTime NowUtc,
        IProgramRunStore Runs, IServiceProvider Services)
    {
        private SoilLedger? _soil;
        public async Task<SoilLedger> SoilAsync(CancellationToken ct) => _soil ??= await Services.GetRequiredService<SoilService>().LoadAsync(ct);

        public WeatherCheck Check { get; } = new(Report, Settings.Rules, Words, NowUtc);
        public string Names(IEnumerable<int> zones) => Words.List(zones.Select(n => Zones.GetValueOrDefault(n)?.Name ?? $"zone {n}"));
    }

    private async Task<Scene> LoadAsync(IServiceProvider services, CancellationToken ct)
    {
        var settings = await services.GetRequiredService<ISettingsStore>().GetAsync(ct);
        var zones = await services.GetRequiredService<IZoneStore>().GetAllAsync(ct);
        return new Scene(settings, TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone), zones.ToDictionary(z => z.Number), new Words(settings), _weather.Usable, NowUtc,
            services.GetRequiredService<IProgramRunStore>(), services);
    }

    // ---- The clockwork

    public Task TickAsync(CancellationToken ct) => Locked(async services =>
    {
        var scene = await LoadAsync(services, ct);
        await FinishEndedAsync(scene, ct);
        if (!_started) await TidyAfterRestartAsync(scene, ct);
        _started = true;
        TellAboutContact();
        if (!scene.Settings.WinterMode) await AddDueAsync(scene, ct);
        else await services.GetRequiredService<ISettingsStore>().UpdateAsync(s => s.ProgramsCheckedAtUtc = scene.NowUtc, ct);

        foreach (var run in await scene.Runs.GetOpenAsync(ct))
        {
            if (run.State == ProgramRunState.Running) await WatchAsync(scene, run, ct);
            else await TryStartAsync(scene, run, ct);
        }
        await FinishEndedAsync(scene, ct); // a hold or a failed start ends at once
        return 0;
    }, ct);

    private async Task TidyAfterRestartAsync(Scene scene, CancellationToken ct)
    {
        foreach (var run in (await scene.Runs.GetOpenAsync(ct)).Where(r => r.State == ProgramRunState.Running))
            await EndAsync(scene, run, ProgramRunState.Stopped, "The app was restarted during the run", ct);
    }

    private void TellAboutContact()
    {
        var now = _watering.Current;
        if (now.Connection == Connection.Lost && !_toldLost && now.Health.LastContactUtc is { } last && NowUtc - last > QuietLoss)
        {
            _toldLost = true;
            _alerts.Add(new Alert(AlertKind.Problem, "No contact with the controller", $"{now.ConnectionProblem} Programs can't run until it is back."));
        }
        else if (now.Connection == Connection.Connected && _toldLost)
        {
            _toldLost = false;
            _alerts.Add(new Alert(AlertKind.Problem, "The controller is back", "Programs run again."));
        }
    }

    private async Task AddDueAsync(Scene scene, CancellationToken ct)
    {
        var settings = scene.Settings;
        var now = scene.NowUtc;
        var from = settings.ProgramsCheckedAtUtc ?? now;
        if (from < now.AddDays(-2)) from = now.AddDays(-2);
        var added = false;
        foreach (var program in await scene.Services.GetRequiredService<IProgramStore>().GetAllAsync(ct))
            foreach (var planned in Schedule.Starts(program, from, now, scene.TimeZone))
            {
                if (await scene.Runs.FindAsync(program.Id, planned, ct) is not null) continue; // skipped ahead of time
                var run = await PlanAsync(scene, program, planned, now, byHand: false, ct);
                await scene.Runs.AddAsync(run, ct);
                added = true;
                if (now - planned > Late) await EndAsync(scene, run, ProgramRunState.Skipped, "The app was off at the time", ct);
                else if (settings.ProgramsPausedUntilUtc > now) await EndAsync(scene, run, ProgramRunState.Skipped, "Programs are paused", ct, quiet: true);
                else if (run.Zones.All(z => z.MinutesLeft == 0)) await EndAsync(scene, run, ProgramRunState.Skipped, program.Kind == ProgramKind.ByNeed ? MoistEnough : "The week's water has been reached", ct, quiet: true);
            }
        if (added || !(now - settings.ProgramsCheckedAtUtc < TimeSpan.FromMinutes(1)))
            await scene.Services.GetRequiredService<ISettingsStore>().UpdateAsync(s => s.ProgramsCheckedAtUtc = now, ct);
    }

    private static async Task<ProgramRun> PlanAsync(Scene scene, WateringProgram program, DateTime planned, DateTime now, bool byHand, CancellationToken ct)
    {
        var zones = program.Zones.Where(z => scene.Zones.GetValueOrDefault(z.Zone)?.InUse == true).ToList();
        var recent = program.Kind == ProgramKind.WeeklyTarget ? await scene.Services.GetRequiredService<IRunStore>().GetSinceAsync(now - WeekSoFar, ct) : [];
        var rain = scene.Check.Rain(now - WeekSoFar, now);
        var soil = NeedsSoil(program) ? await scene.SoilAsync(ct) : null;
        var share = Share(scene, program, soil);
        var next = Next(scene, program, planned);
        return new ProgramRun
        {
            ProgramId = program.Id,
            ProgramName = program.Name,
            PlannedAtUtc = planned,
            GiveUpAtUtc = Schedule.GiveUpAt(program, planned, scene.TimeZone),
            ByHand = byHand,
            IgnoresWeather = byHand || !program.UseWeather,
            State = ProgramRunState.Waiting,
            Zones =
            [
                .. zones.Select(z =>
                {
                    var zone = scene.Zones[z.Zone];
                    var minutes = program.Kind switch
                    {
                        ProgramKind.WeeklyTarget => RunPlan.WeeklyMinutes(z with { WeeklyMillimetres = z.WeeklyMillimetres * share }, zone, program.StartsPerWeek, rain, Watered(recent, zone, now), scene.Settings.MaxRunMinutes),
                        ProgramKind.ByNeed when soil!.Missing(z.Zone) is { } missing => soil.Minutes(z.Zone, missing, now, next, share, scene.Settings.MaxRunMinutes, always: byHand),
                        // Without weather nobody knows what the soil needs, so it gets the zone's usual time.
                        ProgramKind.ByNeed => Scaled(zone.DefaultMinutes, share, scene),
                        _ => Scaled(z.Minutes, share, scene),
                    };
                    return new RunZone(z.Zone, minutes, minutes, minutes > 0 ? null : program.Kind == ProgramKind.ByNeed ? MoistEnough : "Has had this week's water");
                }),
            ],
        };
    }

    private const string MoistEnough = "The soil is moist enough";

    private static bool NeedsSoil(WateringProgram program) => program.Kind == ProgramKind.ByNeed || program.Seasonal;

    private static int Scaled(int minutes, double share, Scene scene) => Math.Clamp((int)Math.Round(minutes * share, MidpointRounding.AwayFromZero), 1, scene.Settings.MaxRunMinutes);

    /// <summary>What to give of a program's usual water, for the season and for saving.</summary>
    private static double Share(Scene scene, WateringProgram program, SoilLedger? soil) =>
        scene.Settings.Rules.WaterPercent / 100.0
        * (program is { Seasonal: true, Kind: ProgramKind.Minutes } && soil?.UsualLoss is { } loss ? Math.Clamp(loss / scene.Settings.Rules.PeakNeed, 0.1, 1.5) : 1);

    private static DateTime? Next(Scene scene, WateringProgram program, DateTime after) =>
        Schedule.Starts(program, after, after.AddDays(14), scene.TimeZone).Select(t => (DateTime?)t).FirstOrDefault();

    private static double Watered(IEnumerable<WateringRun> runs, Zone zone, DateTime now) =>
        runs.Where(r => r.ZoneNumber == zone.Number).Sum(r => ((r.EndedAtUtc ?? now) - r.StartedAtUtc).TotalHours) * zone.RateOrTypical;

    private async Task TryStartAsync(Scene scene, ProgramRun run, CancellationToken ct)
    {
        var now = scene.NowUtc;
        var left = run.Zones.Where(z => z.MinutesLeft > 0).ToList();
        if (now >= run.GiveUpAtUtc)
        {
            await GiveUpAsync(scene, run, left, ct);
            return;
        }

        var program = await FindAsync(scene, run.ProgramId, ct);
        if (CalledOff(scene, program) is { } reason)
        {
            foreach (var zone in left) Drop(run, zone, reason);
            await EndAsync(scene, run, run.StartedAtUtc is null ? ProgramRunState.Skipped : ProgramRunState.Done, reason, ct, quiet: true);
            return;
        }
        if (!run.ByHand && !Allowed(scene))
        {
            await WaitForAsync(scene, run, "Your watering rules don't allow it now", weather: false, ct);
            return;
        }
        if (!run.IgnoresWeather)
        {
            foreach (var zone in left.ToList())
            {
                if (scene.Check.RainOrFrost(scene.Zones[zone.Zone], now, program!.Kind != ProgramKind.ByNeed) is not { } wet) continue;
                Drop(run, zone, Words.Capital(wet), weather: true);
                left.Remove(zone);
            }
        }
        if (!program!.Rehearsal && Obstacle() is { } obstacle && left.Count > 0)
        {
            await WaitForAsync(scene, run, obstacle, weather: false, ct);
            return;
        }

        string? windy = null;
        var ready = left;
        if (!run.IgnoresWeather)
        {
            var held = left.Select(z => (Zone: z, Reason: scene.Check.Wind(scene.Zones[z.Zone], now, now + LookAhead))).Where(h => h.Reason is not null).ToList();
            if (held.Count > 0)
            {
                windy = held[0].Reason!;
                ready = [.. left.Except(held.Select(h => h.Zone))];
                if (scene.Settings.Rules.WhenWindy == WhenWindy.Skip) foreach (var h in held) Drop(run, h.Zone, Words.Capital(h.Reason!), weather: true);
            }
        }

        if (ready.Count > 0 && program.Rehearsal && !run.ByHand)
            await EndAsync(scene, run, ProgramRunState.Rehearsed, $"Would have watered {Words.List(ready.Select(z => $"{scene.Names([z.Zone])} for {z.Minutes} min"))}", ct, quiet: true);
        else if (ready.Count > 0) await StartAsync(scene, run, ready, ct);
        else if (run.Zones.All(z => z.MinutesLeft == 0))
            await EndAsync(scene, run, run.StartedAtUtc is null ? ProgramRunState.Skipped : ProgramRunState.Done, run.Zones.Select(z => z.Note).FirstOrDefault(n => n is not null), ct);
        else await WaitForAsync(scene, run, $"{Words.Capital(windy!)}. {Calmer(scene, run, left)}", weather: true, ct);
    }

    private static bool Allowed(Scene scene) => scene.Settings.Rules.Allows(TimeZoneInfo.ConvertTimeFromUtc(scene.NowUtc, scene.TimeZone));

    /// <summary>Why a waiting run should no longer happen, if someone changed something since.</summary>
    private static string? CalledOff(Scene scene, WateringProgram? program)
    {
        if (scene.Settings.WinterMode) return "Winter mode is on";
        if (scene.Settings.ProgramsPausedUntilUtc > scene.NowUtc) return "Programs are paused";
        return program switch { null => "The program was deleted", { Enabled: false } => "The program was switched off", _ => null };
    }

    private static async Task<WateringProgram?> FindAsync(Scene scene, Guid id, CancellationToken ct) =>
        (await scene.Services.GetRequiredService<IProgramStore>().GetAllAsync(ct)).FirstOrDefault(p => p.Id == id);

    private static string Calmer(Scene scene, ProgramRun run, IEnumerable<RunZone> left)
    {
        var from = left.Select(z => scene.Check.CalmFrom(scene.Zones[z.Zone], scene.NowUtc, run.GiveUpAtUtc)).Where(t => t is not null).Min();
        return from is { } t && t > scene.NowUtc ? $"It should be calmer from about {scene.Words.Time(t)}"
            : $"It waits until {scene.Words.Time(run.GiveUpAtUtc)} at the latest";
    }

    private static void Drop(ProgramRun run, RunZone zone, string note, bool weather = false) =>
        run.Zones = [.. run.Zones.Select(z => z.Zone == zone.Zone ? z with { MinutesLeft = 0, Note = note, SavedMinutes = weather ? z.MinutesLeft : 0 } : z)];

    private string? Obstacle() => _watering.Current switch
    {
        { Connection: not Connection.Connected } => "There is no contact with the controller",
        { Status.Enabled: false } => "The controller is switched off",
        { Status.RainSensorWet: true } => "The rain sensor is wet",
        { Status.Active: not null } or { Sequence: not null } => "Something else is watering",
        _ => null,
    };

    private async Task StartAsync(Scene scene, ProgramRun run, IReadOnlyList<RunZone> ready, CancellationToken ct)
    {
        var program = await FindAsync(scene, run.ProgramId, ct);
        int LongestPart(int zone) => program?.SplitMinutes == WateringProgram.SplitBySoil ? SoilFigures.For(scene.Zones[zone]).PartMinutes ?? 0 : program?.SplitMinutes ?? 0;
        var request = RunPlan.Build(ready, LongestPart, program?.SoakMinutes ?? 0, program?.RestSeconds ?? 0, new RunOrigin(null, run.Id, run.ProgramName));
        var first = run.StartedAtUtc is null;
        run.State = ProgramRunState.Running;
        run.StartedAtUtc ??= scene.NowUtc;
        run.Reason = scene.Check.HasWeather || run.IgnoresWeather || scene.Settings.Latitude is null ? null : "No recent weather, so it ran as usual";
        await scene.Runs.UpdateAsync(run, ct); // saved first, so that a crash can't start it twice
        try
        {
            await _watering.StartAsync(request, CancellationToken.None);
            if (first) _alerts.Add(new Alert(AlertKind.ProgramStarted, $"{run.ProgramName} has started", $"{scene.Names(ready.Select(z => z.Zone))}, {Math.Round(ready.Sum(z => z.MinutesLeft))} minutes in all."));
        }
        catch (Exception e) when (e is WateringException or ControllerException)
        {
            _log.LogWarning(e, "The program {Program} didn't start", run.ProgramName);
            if (first) run.StartedAtUtc = null;
            await WaitForAsync(scene, run, e.Message.TrimEnd('.'), weather: false, ct); // tried again until its deadline
        }
    }

    /// <summary>Holds a run whose weather has turned, or that has reached a time when watering isn't allowed.</summary>
    private async Task WatchAsync(Scene scene, ProgramRun run, CancellationToken ct)
    {
        if (run.ByHand || _watering.Current.Sequence is not { State: SequenceState.Watering } sequence) return;
        var zone = scene.Zones.GetValueOrDefault(sequence.Steps[sequence.Index].Zone);
        if (zone is null || (Allowed(scene) && (run.IgnoresWeather || scene.Check.Wind(zone, scene.NowUtc, scene.NowUtc, underWay: true) is null))) return;
        try { await _watering.HoldAsync(run.Id, CancellationToken.None); }
        catch (ControllerException e) { _log.LogWarning(e, "Couldn't hold the program"); }
    }

    private async Task FinishEndedAsync(Scene scene, CancellationToken ct)
    {
        while (_ended.TryDequeue(out var result))
        {
            if (await scene.Runs.GetAsync(result.Request.Origin.ProgramRunId!.Value, ct) is not { State: ProgramRunState.Running } run) continue;
            run.Zones = RunPlan.After(run.Zones, result);
            var left = run.Zones.Where(z => z.MinutesLeft > 0).ToList();
            switch (result.End)
            {
                case SequenceEnd.Completed when left.Count == 0:
                    await EndAsync(scene, run, ProgramRunState.Done, run.Reason, ct);
                    break;
                case SequenceEnd.Completed or SequenceEnd.Held:
                    run.State = ProgramRunState.Waiting; // the zones held back earlier are still to come
                    run.Reason = null;
                    await scene.Runs.UpdateAsync(run, ct);
                    Wake();
                    break;
                case SequenceEnd.Failed:
                    await EndAsync(scene, run, ProgramRunState.Failed, "The controller stopped answering or didn't start a zone", ct);
                    break;
                default:
                    await EndAsync(scene, run, ProgramRunState.Stopped, result.End == SequenceEnd.Stopped ? "Stopped by someone" : "Stopped at the controller, or by its rain sensor", ct);
                    break;
            }
        }
    }

    private async Task GiveUpAsync(Scene scene, ProgramRun run, List<RunZone> left, CancellationToken ct)
    {
        var reason = run.Reason ?? "Its time ran out";
        foreach (var zone in left) Drop(run, zone, $"Dropped: {reason}", run.WaitsForWeather);
        await EndAsync(scene, run, run.StartedAtUtc is null ? ProgramRunState.Skipped : ProgramRunState.Done, $"Gave up at {scene.Words.Time(run.GiveUpAtUtc)}. {reason}", ct);
    }

    private async Task WaitForAsync(Scene scene, ProgramRun run, string reason, bool weather, CancellationToken ct)
    {
        var news = run.Reason is null && weather;
        run.State = ProgramRunState.Waiting;
        run.Reason = reason;
        run.WaitsForWeather = weather;
        await scene.Runs.UpdateAsync(run, ct);
        if (news) _alerts.Add(new Alert(AlertKind.ProgramWaiting, $"{run.ProgramName} is waiting", reason + "."));
    }

    private async Task EndAsync(Scene scene, ProgramRun run, ProgramRunState state, string? reason, CancellationToken ct, bool quiet = false)
    {
        run.State = state;
        run.Reason = reason;
        run.EndedAtUtc = scene.NowUtc;
        await scene.Runs.UpdateAsync(run, ct);
        if (quiet) return;
        var text = reason is null ? "" : reason + ".";
        var missed = run.Zones.Where(z => z.Note is not null).Select(z => z.Zone).ToList();
        _alerts.Add(state switch
        {
            ProgramRunState.Done when missed.Count > 0 => new Alert(AlertKind.ProgramFinished, $"{run.ProgramName} is done", $"Without {scene.Names(missed)}. {text}".TrimEnd()),
            ProgramRunState.Done => new Alert(AlertKind.ProgramFinished, $"{run.ProgramName} is done", $"{scene.Names(run.Zones.Select(z => z.Zone))}. {text}".TrimEnd()),
            ProgramRunState.Skipped => new Alert(AlertKind.ProgramSkipped, $"{run.ProgramName} was skipped", text),
            ProgramRunState.Failed => new Alert(AlertKind.Problem, $"{run.ProgramName} failed", text),
            _ => new Alert(AlertKind.ProgramSkipped, $"{run.ProgramName} ended early", text),
        });
    }

    // ---- What people do

    /// <summary>Waters now, whatever the weather.</summary>
    public async Task RunNowAsync(Guid programId, CancellationToken ct)
    {
        await Locked(async services =>
        {
            var scene = await LoadAsync(services, ct);
            if (scene.Settings.WinterMode) throw new WateringException("Winter mode is on. Turn it off before watering.");
            if (Obstacle() is { } obstacle) throw new WateringException(obstacle + ".");
            var program = (await services.GetRequiredService<IProgramStore>().GetAllAsync(ct)).FirstOrDefault(p => p.Id == programId) ?? throw new WateringException("That program is gone.");
            var run = await PlanAsync(scene, program, scene.NowUtc, scene.NowUtc, byHand: true, ct);
            if (run.Zones.All(z => z.MinutesLeft == 0)) throw new WateringException(program.Kind == ProgramKind.ByNeed ? "The soil in every zone is full." : "Every zone has had this week's water.");
            await scene.Runs.AddAsync(run, ct);
            await StartAsync(scene, run, [.. run.Zones.Where(z => z.MinutesLeft > 0)], ct);
            if (run.State == ProgramRunState.Running) return 0;
            var problem = run.Reason;
            await EndAsync(scene, run, ProgramRunState.Failed, problem, ct, quiet: true);
            throw new WateringException(problem + ".");
        }, ct);
    }

    /// <summary>Leaves out one coming start, or one that is waiting.</summary>
    public Task SkipAsync(Guid programId, DateTime plannedAtUtc, string userName, CancellationToken ct) => Locked(async services =>
    {
        var scene = await LoadAsync(services, ct);
        var reason = $"Skipped by {userName}";
        if (await scene.Runs.FindAsync(programId, plannedAtUtc, ct) is { } run)
        {
            if (run.State != ProgramRunState.Waiting) return 0;
            foreach (var zone in run.Zones.Where(z => z.MinutesLeft > 0)) Drop(run, zone, reason);
            await EndAsync(scene, run, run.StartedAtUtc is null ? ProgramRunState.Skipped : ProgramRunState.Done, reason, ct, quiet: true);
            return 0;
        }
        var program = (await services.GetRequiredService<IProgramStore>().GetAllAsync(ct)).FirstOrDefault(p => p.Id == programId) ?? throw new WateringException("That program is gone.");
        if (!Schedule.Starts(program, plannedAtUtc.AddSeconds(-1), plannedAtUtc, scene.TimeZone).Contains(plannedAtUtc)) throw new WateringException("The program doesn't start then any more.");
        await scene.Runs.AddAsync(new ProgramRun
        {
            ProgramId = programId, ProgramName = program.Name, PlannedAtUtc = plannedAtUtc, GiveUpAtUtc = plannedAtUtc, EndedAtUtc = scene.NowUtc,
            State = ProgramRunState.Skipped, Reason = reason, Zones = [.. program.Zones.Select(z => new RunZone(z.Zone, z.Minutes, 0, reason))],
        }, ct);
        return 0;
    }, ct);

    public Task UnskipAsync(Guid programId, DateTime plannedAtUtc, CancellationToken ct) => Locked(async services =>
    {
        var runs = services.GetRequiredService<IProgramRunStore>();
        if (plannedAtUtc > NowUtc && await runs.FindAsync(programId, plannedAtUtc, ct) is { } run) await runs.RemoveAsync(run.Id, ct);
        return 0;
    }, ct);

    /// <summary>Moves the controller's own programs here and switches them off there, so that nothing waters twice.</summary>
    public async Task<int> ImportAsync(CancellationToken ct)
    {
        var found = (await _watering.GetProgramsAsync(ct) ?? []).Where(p => p.ZoneMinutes.Any(m => m > 0)).ToList();
        return await Locked(async services =>
        {
            var scene = await LoadAsync(services, ct);
            var store = services.GetRequiredService<IProgramStore>();
            foreach (var old in found)
            {
                // Off first: if that fails, there is no copy here that would water as well.
                if (old.Enabled) await _watering.SaveProgramAsync(old with { Enabled = false }, CancellationToken.None);
                await store.SaveAsync(new WateringProgram
                {
                    Name = $"Program {old.Number}",
                    Enabled = old.Enabled,
                    Days = [.. old.Days],
                    Parity = old.Parity,
                    EveryNDays = old.EveryNDays,
                    CountFrom = Schedule.Day(scene.NowUtc, scene.TimeZone),
                    StartTimes = [.. old.StartTimes],
                    Zones = [.. old.ZoneMinutes.Select((m, i) => new ProgramZone(i + 1, Math.Min(m, scene.Settings.MaxRunMinutes))).Where(z => z.Minutes > 0)],
                }, CancellationToken.None);
            }
            return found.Count;
        }, ct);
    }

    // ---- What is coming

    public async Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int days, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var scene = await LoadAsync(scope.ServiceProvider, ct);
        if (scene.Settings.WinterMode) return [];
        var skipped = (await scene.Runs.GetPlannedAfterAsync(scene.NowUtc, ct)).Select(r => (r.ProgramId, r.PlannedAtUtc)).ToHashSet();
        var programs = await scope.ServiceProvider.GetRequiredService<IProgramStore>().GetAllAsync(ct);
        var soil = programs.Any(NeedsSoil) ? await scene.SoilAsync(ct) : null;
        var ground = new Dictionary<int, (DateTime At, double Missing)>(); // as each run would leave it
        var upcoming = new List<UpcomingRun>();
        foreach (var (program, at) in programs.SelectMany(p => Schedule.Starts(p, scene.NowUtc, scene.NowUtc.AddDays(days), scene.TimeZone).Select(at => (Program: p, At: at)))
                     .Where(s => !(s.At < scene.Settings.ProgramsPausedUntilUtc)).OrderBy(s => s.At).Take(40))
        {
            var zones = ExpectedZones(scene, program, at, soil, ground);
            var skip = skipped.Contains((program.Id, at));
            var (outlook, reason) = zones.Count == 0 ? (Outlook.Skips, MoistEnough) : Predict(scene, program, at, zones);
            if (soil is not null && !skip && outlook != Outlook.Skips && !program.Rehearsal)
                foreach (var z in zones)
                    if (MissingAt(z.Zone, at, soil, ground) is { } missing) ground[z.Zone] = (at, soil.After(z.Zone, missing, z.Minutes));
            upcoming.Add(new UpcomingRun(program.Id, program.Name, at, zones, skip, outlook, reason));
        }
        return upcoming;
    }

    private static double? MissingAt(int zone, DateTime at, SoilLedger soil, Dictionary<int, (DateTime At, double Missing)> ground)
    {
        if (!ground.TryGetValue(zone, out var last))
        {
            if (soil.Missing(zone) is not { } now) return null;
            last = (soil.NowUtc, now);
        }
        return soil.Ahead(zone, last.Missing, last.At, at);
    }

    /// <summary>Which zones would run and for how long, as far as that can be told now.</summary>
    private static List<ZoneRun> ExpectedZones(Scene scene, WateringProgram program, DateTime at, SoilLedger? soil, Dictionary<int, (DateTime At, double Missing)> ground)
    {
        var share = Share(scene, program, soil);
        var max = scene.Settings.MaxRunMinutes;
        return
        [
            .. program.Zones.Where(z => scene.Zones.GetValueOrDefault(z.Zone)?.InUse == true).Select(z => new ZoneRun(z.Zone, program.Kind switch
            {
                ProgramKind.WeeklyTarget => Math.Clamp((int)Math.Round(z.WeeklyMillimetres * share / program.StartsPerWeek / scene.Zones[z.Zone].RateOrTypical * 60), 1, max),
                ProgramKind.ByNeed when MissingAt(z.Zone, at, soil!, ground) is { } missing => soil!.Minutes(z.Zone, missing, at, Next(scene, program, at), share, max),
                ProgramKind.ByNeed => Scaled(scene.Zones[z.Zone].DefaultMinutes, share, scene),
                _ => Scaled(z.Minutes, share, scene),
            })).Where(z => z.Minutes > 0),
        ];
    }

    private static (Outlook, string?) Predict(Scene scene, WateringProgram program, DateTime at, List<ZoneRun> runs)
    {
        if (!scene.Settings.Rules.Allows(TimeZoneInfo.ConvertTimeFromUtc(at, scene.TimeZone))) return (Outlook.Waits, "Your watering rules don't allow it then");
        if (!program.UseWeather) return (Outlook.Runs, null);
        if (scene.Report is null || !scene.Report.Hours.Any(h => h.EndUtc > at)) return (Outlook.TooFarAhead, null);
        var zones = runs.Select(z => scene.Zones[z.Zone]).ToList();
        var wet = zones.Select(z => scene.Check.RainOrFrost(z, at, program.Kind != ProgramKind.ByNeed)).ToList();
        if (wet.Count > 0 && wet.All(w => w is not null)) return (Outlook.Skips, Words.Capital(wet[0]!));
        var windy = zones.Select(z => (Zone: z, Reason: scene.Check.Wind(z, at, at + LookAhead))).FirstOrDefault(z => z.Reason is not null);
        if (windy.Reason is null) return (Outlook.Runs, null);
        if (scene.Settings.Rules.WhenWindy == WhenWindy.Skip) return (Outlook.Skips, Words.Capital(windy.Reason));
        var calm = scene.Check.CalmFrom(windy.Zone, at, Schedule.GiveUpAt(program, at, scene.TimeZone));
        return calm is null ? (Outlook.Skips, $"{Words.Capital(windy.Reason)}, with no calm spell in time")
            : (Outlook.Waits, $"{Words.Capital(windy.Reason)}. Calmer from about {scene.Words.Time(calm.Value)}");
    }

    private async Task<T> Locked<T>(Func<IServiceProvider, Task<T>> action, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            return await action(scope.ServiceProvider);
        }
        finally { _lock.Release(); }
    }
}

public sealed class ProgramMonitor(ProgramService programs, ILogger<ProgramMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await programs.WaitAsync(stoppingToken);
                await programs.TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError(e, "Checking the programs failed"); }
        }
    }
}
