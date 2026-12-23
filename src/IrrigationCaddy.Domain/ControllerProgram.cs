namespace IrrigationCaddy.Domain;

public enum DayParity { Any, Odd, Even }

/// <summary>A program stored in the controller itself, which runs without this app.</summary>
public sealed record ControllerProgram
{
    public const int MaxStartTimes = 5;

    public required int Number { get; init; }
    public required bool Enabled { get; init; }
    /// <summary>
    /// Weekdays it may run on. <see cref="Parity"/> and <see cref="EveryNDays"/> narrow these further, so a
    /// program without weekdays never runs.
    /// </summary>
    public required IReadOnlyList<DayOfWeek> Days { get; init; }
    public DayParity Parity { get; init; }
    /// <summary>0 when unused, otherwise 1 to 30.</summary>
    public int EveryNDays { get; init; }
    public required IReadOnlyList<TimeOnly> StartTimes { get; init; }
    /// <summary>Minutes per zone; index 0 is zone 1.</summary>
    public required IReadOnlyList<int> ZoneMinutes { get; init; }

    public string? Validate(int zoneCount, int maxMinutes)
    {
        if (StartTimes.Count is < 1 or > MaxStartTimes) return $"A program needs 1 to {MaxStartTimes} start times.";
        if (StartTimes.Distinct().Count() != StartTimes.Count) return "Two start times are the same.";
        if (EveryNDays is < 0 or > 30) return "The interval must be 1 to 30 days.";
        if (EveryNDays > 0 && Parity != DayParity.Any) return "Choose either odd/even days or an interval, not both.";
        if (ZoneMinutes.Count != zoneCount) return $"This controller has {zoneCount} zones.";
        if (ZoneMinutes.Any(m => m < 0)) return "Minutes can't be negative.";
        if (ZoneMinutes.Any(m => m > maxMinutes)) return $"A zone can run for at most {maxMinutes} minutes.";
        if (Enabled && Days.Count == 0) return "Choose at least one day.";
        return null;
    }

    public bool SameAs(ControllerProgram other) =>
        Number == other.Number && Enabled == other.Enabled && Parity == other.Parity && EveryNDays == other.EveryNDays
        && Days.ToHashSet().SetEquals(other.Days)
        && StartTimes.ToHashSet().SetEquals(other.StartTimes)
        && ZoneMinutes.SequenceEqual(other.ZoneMinutes);
}
