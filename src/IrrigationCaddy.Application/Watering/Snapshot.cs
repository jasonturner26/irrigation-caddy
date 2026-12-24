using IrrigationCaddy.Application.Controllers;

namespace IrrigationCaddy.Application.Watering;

public enum Connection { NotSetUp, Connecting, Connected, Lost }

/// <summary>Everything a live screen needs to show.</summary>
public sealed record Snapshot
{
    public required Connection Connection { get; init; }
    public string? ConnectionProblem { get; init; }
    public ControllerStatus? Status { get; init; }
    public bool WinterMode { get; init; }
    /// <summary>When <see cref="Status"/> was read.</summary>
    public DateTime? ReadAtUtc { get; init; }
}
