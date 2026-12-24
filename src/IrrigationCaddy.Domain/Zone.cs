namespace IrrigationCaddy.Domain;

/// <summary>A watering zone. <see cref="Number"/> is the controller's own output number.</summary>
public sealed class Zone
{
    public const int MaxNameLength = 40;

    public required int Number { get; init; }
    public required string Name { get; set; }
    /// <summary>Unused outputs are hidden from everyday screens and can't be started.</summary>
    public bool InUse { get; set; } = true;
    public int DefaultMinutes { get; set; } = 10;
}
