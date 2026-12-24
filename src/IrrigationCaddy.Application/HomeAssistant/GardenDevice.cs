using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IrrigationCaddy.Application.HomeAssistant;

/// <param name="Platform">What Home Assistant calls this kind of thing, such as "valve".</param>
/// <param name="Options">In the words of Home Assistant's MQTT discovery.</param>
/// <param name="State">Null for things without one, such as buttons. "None" means unknown.</param>
public sealed record Entity(string Id, string Platform, string Name, IReadOnlyDictionary<string, object> Options, string? State = null, bool TakesCommands = false);

/// <summary>
/// The garden as one device in Home Assistant: a valve and a soil sensor for each zone, a switch and a button for each
/// program, and a few for the whole.
/// </summary>
public sealed class GardenDevice(IServiceScopeFactory scopes, WateringService watering, ProgramService programs, TimeProvider time)
{
    public const string UserName = "Home Assistant";
    private const string On = "ON", Off = "OFF", Unknown = "None";
    /// <summary>For what needs much reading, such as the soil and the coming starts.</summary>
    private static readonly TimeSpan SlowEvery = TimeSpan.FromSeconds(30);

    private sealed record Slow(
        DateTime AtUtc, IReadOnlyList<Zone> Zones, IReadOnlyList<WateringProgram> Programs, UpcomingRun? Next, ProgramRun? Last,
        IReadOnlyDictionary<int, double> Moisture);

    private Slow? _slow;

    /// <summary>Everything about the garden now.</summary>
    public async Task<IReadOnlyList<Entity>> LookAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (_slow is null || now - _slow.AtUtc >= SlowEvery) _slow = await ReadAsync(now, ct);
        var (_, zones, all, next, last, moisture) = _slow;
        var snapshot = watering.Current;
        var active = snapshot.Status?.Active;
        var names = zones.ToDictionary(z => z.Number, z => z.Name);

        var entities = new List<Entity>
        {
            new("watering", "sensor", "Watering", With("icon", "mdi:sprinkler-variant"), snapshot.Status is null ? Unknown : active is null ? "Nothing" : names.GetValueOrDefault(active.Zone) ?? $"Zone {active.Zone}"),
            new("time_left", "sensor", "Time left for the zone", With("device_class", "duration", "unit_of_measurement", "min"), snapshot.Status is null ? Unknown : $"{Math.Ceiling((active?.SecondsLeft ?? 0) / 60.0)}"),
            new("next_start", "sensor", "Next start", With("device_class", "timestamp"), next is null ? Unknown : $"{next.PlannedAtUtc:yyyy-MM-ddTHH:mm:ss}+00:00"),
            new("next_program", "sensor", "Next program", With("icon", "mdi:calendar-clock"), next is null ? "None planned" : Short(next.Reason is null ? next.ProgramName : $"{next.ProgramName}: {next.Reason}")),
            new("last_program", "sensor", "Last program", With("icon", "mdi:history"), last is null ? "None yet" : Short($"{last.ProgramName}: {(last.Reason ?? last.State.ToString()).ToLowerInvariant()}")),
            new("stop", "button", "Stop watering", With("icon", "mdi:stop"), TakesCommands: true),
            new("skip_next", "button", "Skip the next start", With("icon", "mdi:skip-next"), TakesCommands: true),
            new("winter_mode", "switch", "Winter mode", With("icon", "mdi:snowflake", "entity_category", "config"), snapshot.WinterMode ? On : Off, true),
            new("controller", "binary_sensor", "Controller", With("device_class", "connectivity", "entity_category", "diagnostic"), snapshot.Connection == Connection.Connected ? On : Off),
        };
        foreach (var zone in zones)
        {
            entities.Add(new Entity($"zone_{zone.Number}", "valve", zone.Name, With("device_class", "water"), snapshot.Status is null ? Unknown : active?.Zone == zone.Number ? "open" : "closed", true));
            entities.Add(new Entity($"zone_{zone.Number}_moisture", "sensor", $"{zone.Name} soil moisture", With("device_class", "moisture", "unit_of_measurement", "%", "state_class", "measurement"),
                moisture.TryGetValue(zone.Number, out var share) ? $"{Math.Round(share * 100)}" : Unknown));
        }
        foreach (var program in all)
        {
            entities.Add(new Entity($"program_{program.Id:N}", "switch", program.Name, With("icon", "mdi:calendar-check"), program.Enabled ? On : Off, true));
            entities.Add(new Entity($"program_{program.Id:N}_run", "button", $"Run {program.Name}", With("icon", "mdi:play"), TakesCommands: true));
        }
        return entities;
    }

    private async Task<Slow> ReadAsync(DateTime now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var zones = (await scope.ServiceProvider.GetRequiredService<IZoneStore>().GetAllAsync(ct)).Where(z => z.InUse).ToList();
        var soil = await scope.ServiceProvider.GetRequiredService<SoilService>().LoadAsync(ct);
        return new Slow(now, zones,
            await scope.ServiceProvider.GetRequiredService<IProgramStore>().GetAllAsync(ct),
            (await programs.GetUpcomingAsync(7, ct)).FirstOrDefault(u => !u.Skipped),
            (await scope.ServiceProvider.GetRequiredService<IProgramRunStore>().GetRecentAsync(now.AddSeconds(1), 5, ct)).FirstOrDefault(r => r.EndedAtUtc is not null),
            zones.Where(z => soil.Missing(z.Number) is not null).ToDictionary(z => z.Number, z => 1 - soil.Missing(z.Number)!.Value / SoilFigures.For(z).Capacity));
    }

    /// <summary>Does what Home Assistant asks. Failures are exceptions with a message fit to show.</summary>
    public async Task ObeyAsync(string id, string command, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            switch (id)
            {
                case "stop": await watering.StopAllAsync(ct); return;
                case "winter_mode" when command is On or Off: await watering.SetWinterModeAsync(command == On, ct); return;
                case "skip_next":
                    if ((await programs.GetUpcomingAsync(7, ct)).FirstOrDefault(u => !u.Skipped) is { } next) await programs.SkipAsync(next.ProgramId, next.PlannedAtUtc, UserName, ct);
                    return;
            }
            if (id.StartsWith("zone_") && int.TryParse(id[5..], out var number))
            {
                if (command == "CLOSE" && watering.Current.Status?.Active?.Zone == number) await watering.StopAllAsync(ct);
                if (command != "OPEN" || (await services.GetRequiredService<IZoneStore>().GetAllAsync(ct)).FirstOrDefault(z => z.Number == number) is not { } zone) return;
                await watering.StartAsync(new SequenceRequest([new ZoneRun(number, zone.DefaultMinutes)], 0, new RunOrigin(UserName)), ct);
            }
            else if (id.StartsWith("program_"))
            {
                var run = id.EndsWith("_run");
                if (!Guid.TryParseExact(run ? id[8..^4] : id[8..], "N", out var programId)) return;
                if (run) { await programs.RunNowAsync(programId, ct); return; }
                var store = services.GetRequiredService<IProgramStore>();
                if (command is not (On or Off) || (await store.GetAllAsync(ct)).FirstOrDefault(p => p.Id == programId) is not { } program) return;
                program.Enabled = command == On;
                await store.SaveAsync(program, ct);
            }
        }
        finally { _slow = null; }
    }

    /// <summary>Home Assistant refuses longer states.</summary>
    private static string Short(string text) => text.Length <= 250 ? text : text[..249] + "…";

    private static Dictionary<string, object> With(params string[] pairs) => pairs.Chunk(2).ToDictionary(p => p[0], p => (object)p[1]);
}
