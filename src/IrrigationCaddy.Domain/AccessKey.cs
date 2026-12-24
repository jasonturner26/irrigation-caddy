namespace IrrigationCaddy.Domain;

/// <summary>Lets another program, such as an assistant or a phone's shortcut, act for one user. Every key may read.</summary>
public sealed class AccessKey
{
    public const int MaxNameLength = 60;

    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; init; }
    public required string Name { get; init; }
    /// <summary>The key itself is shown once and never stored.</summary>
    public required string Hash { get; init; }
    /// <summary>May start, stop and skip watering.</summary>
    public bool MayWater { get; init; }
    /// <summary>May change zones, programs and rules.</summary>
    public bool MayChange { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public DateTime? LastUsedAtUtc { get; set; }
}
