namespace IrrigationCaddy.Domain;

public enum ProgramRunState
{
    /// <summary>Due, but held back by the weather, another run or the controller.</summary>
    Waiting,
    Running,
    Done,
    /// <summary>Nothing watered, on purpose.</summary>
    Skipped,
    /// <summary>Someone or something ended it early.</summary>
    Stopped,
    Failed,
    /// <summary>Only noted what it would have done.</summary>
    Rehearsed,
}

/// <param name="Minutes">What the zone was to get in all.</param>
/// <param name="MinutesLeft">What it still has to get.</param>
/// <param name="Note">Why it was skipped.</param>
/// <param name="SavedMinutes">What it didn't get because of the weather.</param>
public sealed record RunZone(int Zone, int Minutes, double MinutesLeft, string? Note = null, double SavedMinutes = 0);

/// <summary>One start of a program, whether or not it watered.</summary>
public sealed class ProgramRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ProgramId { get; init; }
    /// <summary>Kept, because the program may be renamed or deleted.</summary>
    public required string ProgramName { get; init; }
    public required DateTime PlannedAtUtc { get; init; }
    /// <summary>When it stops waiting.</summary>
    public required DateTime GiveUpAtUtc { get; init; }
    /// <summary>Started by hand, so neither the weather nor the watering rules hold it back.</summary>
    public bool ByHand { get; init; }
    public bool IgnoresWeather { get; init; }
    public ProgramRunState State { get; set; }
    /// <summary>In plain words, why it is waiting, was skipped or ended early.</summary>
    public string? Reason { get; set; }
    public bool WaitsForWeather { get; set; }
    public List<RunZone> Zones { get; set; } = [];
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
}
