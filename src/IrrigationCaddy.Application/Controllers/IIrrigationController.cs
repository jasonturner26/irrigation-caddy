using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Controllers;

/// <summary>
/// The one interface between the app and a sprinkler controller. A command must return only once the
/// controller has been seen to obey it, and throw a <see cref="ControllerException"/> otherwise.
/// </summary>
public interface IIrrigationController : IDisposable
{
    Task<ControllerInfo> GetInfoAsync(CancellationToken ct = default);
    Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Waters the zones one after another, replacing any manual run. A controller may choose the order; the
    /// Irrigation Caddy always goes by zone number. Every run has a fixed length that the
    /// controller must time by itself, so watering ends even if this app stops.
    /// </summary>
    Task StartAsync(IReadOnlyList<ZoneRun> zones, CancellationToken ct = default);

    /// <summary>Ends the current zone. The next one in the run, if any, starts.</summary>
    Task SkipZoneAsync(CancellationToken ct = default);

    /// <summary>Ends all watering, whatever started it, and leaves nothing waiting to resume.</summary>
    Task StopAllAsync(CancellationToken ct = default);

    /// <summary>Switches the controller on or off. Neither may resume or start any watering.</summary>
    Task SetEnabledAsync(bool enabled, CancellationToken ct = default);
}

/// <summary>Implemented by controllers that can store programs of their own.</summary>
public interface IStoresPrograms
{
    int ProgramCount { get; }
    Task<ControllerProgram> GetProgramAsync(int number, CancellationToken ct = default);
    Task SaveProgramAsync(ControllerProgram program, CancellationToken ct = default);
}

/// <summary>Implemented by controllers with a clock that can drift.</summary>
public interface IHasClock
{
    /// <summary>The controller's local time, without a time zone.</summary>
    Task<DateTime> GetClockAsync(CancellationToken ct = default);
    Task SetClockAsync(DateTime localTime, CancellationToken ct = default);
}

public sealed record ZoneRun(int Zone, int Minutes);

public sealed record ControllerInfo(string Model, string? Firmware, int ZoneCount, IReadOnlyList<string?> ZoneNames);

public sealed record ControllerStatus
{
    public required bool Enabled { get; init; }
    /// <summary>True only when a rain sensor is in use and wet.</summary>
    public bool RainSensorWet { get; init; }
    public ActiveZone? Active { get; init; }
    /// <summary>Zones still to come in the current run.</summary>
    public IReadOnlyList<ZoneRun> Waiting { get; init; } = [];
}

/// <param name="ProgramNumber">Set when one of the controller's own programs started this run.</param>
public sealed record ActiveZone(int Zone, int SecondsLeft, int PlannedSeconds, int? ProgramNumber);
