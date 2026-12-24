namespace IrrigationCaddy.Domain;

/// <summary>A run that someone saved to start again with one tap.</summary>
public sealed class QuickStart
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required List<ZoneRun> Zones { get; set; }
}
