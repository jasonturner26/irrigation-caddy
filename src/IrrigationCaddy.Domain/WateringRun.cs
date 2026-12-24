namespace IrrigationCaddy.Domain;

public enum RunSource
{
    /// <summary>Started by someone in this app.</summary>
    App,
    /// <summary>Started by one of this app's own programs.</summary>
    Program,
    /// <summary>Started by a program saved in the controller.</summary>
    ControllerProgram,
    /// <summary>Started by hand somewhere else, such as the controller's own page.</summary>
    Elsewhere,
}

public enum RunOutcome { Running, Completed, Stopped, Unknown }

/// <summary>One zone watering once.</summary>
public sealed class WateringRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int ZoneNumber { get; init; }
    public required RunSource Source { get; init; }
    public int? ProgramNumber { get; init; }
    public string? StartedBy { get; init; }
    /// <summary>For <see cref="RunSource.Program"/>.</summary>
    public string? ProgramName { get; init; }
    public required DateTime StartedAtUtc { get; init; }
    public required int PlannedSeconds { get; init; }
    public DateTime? EndedAtUtc { get; set; }
    public RunOutcome Outcome { get; set; } = RunOutcome.Running;
}
