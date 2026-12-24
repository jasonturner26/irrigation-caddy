using IrrigationCaddy.Application.Controllers;

namespace IrrigationCaddy.Application.Watering;

public enum Connection { NotSetUp, Connecting, Connected, Lost }

/// <summary>Everything a live screen needs to show.</summary>
public sealed record Snapshot
{
    public required Connection Connection { get; init; }
    public string? ConnectionProblem { get; init; }
    public ControllerStatus? Status { get; init; }
    public SequenceView? Sequence { get; init; }
    public bool WinterMode { get; init; }
    /// <summary>When <see cref="Status"/> was read.</summary>
    public DateTime? ReadAtUtc { get; init; }
    public ControllerHealth Health { get; init; } = new();
}

/// <summary>Slower-changing facts, kept from the last time that they were read.</summary>
public sealed record ControllerHealth
{
    public DateTime? LastContactUtc { get; init; }
    public ControllerOptions? Options { get; init; }
    /// <summary>How far out the clock was at the last check, before any correction.</summary>
    public int? ClockErrorSeconds { get; init; }
    public DateTime? CheckedAtUtc { get; init; }
}
