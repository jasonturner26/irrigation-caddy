namespace IrrigationCaddy.Domain;

/// <summary>What the zone waters with. Sprays drift in wind the most, and drip not at all.</summary>
public enum ZoneType { Spray, Rotor, Drip, Other }

/// <summary>A watering zone. <see cref="Number"/> is the controller's own output number.</summary>
public sealed class Zone
{
    public const int MaxNameLength = 40;

    public required int Number { get; init; }
    public required string Name { get; set; }
    public ZoneType Type { get; set; } = ZoneType.Spray;
    /// <summary>Unused outputs are hidden from everyday screens and can't be started.</summary>
    public bool InUse { get; set; } = true;
    public int DefaultMinutes { get; set; } = 10;
    /// <summary>Optional. How much water the zone uses.</summary>
    public double? LitresPerMinute { get; set; }
    /// <summary>Optional. How deep the zone waters in an hour.</summary>
    public double? MillimetresPerHour { get; set; }
}
