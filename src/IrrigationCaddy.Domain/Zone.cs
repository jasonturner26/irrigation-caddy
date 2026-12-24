namespace IrrigationCaddy.Domain;

/// <summary>What the zone waters with. Sprays drift in wind the most, and drip not at all.</summary>
public enum ZoneType { Spray, Rotor, Drip, Other }

public enum WindRule
{
    /// <summary>The limit for all zones, or none for drip.</summary>
    Usual,
    Own,
    None,
}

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
    public WindRule WindRule { get; set; }
    /// <summary>km/h, for <see cref="WindRule.Own"/>.</summary>
    public double? OwnWindLimit { get; set; }
    /// <summary>For zones under a roof or in a greenhouse.</summary>
    public bool Covered { get; set; }
    /// <summary>Plants, soil and sun, for watering by need.</summary>
    public ZoneGround Ground { get; set; } = new();
    /// <summary>Optional. How much water the zone uses.</summary>
    public double? LitresPerMinute { get; set; }
    /// <summary>Optional. How deep the zone waters in an hour.</summary>
    public double? MillimetresPerHour { get; set; }

    /// <summary>The measured rate or, without one, what is typical for the type.</summary>
    public double RateOrTypical => MillimetresPerHour ?? Type switch { ZoneType.Spray => 40, ZoneType.Rotor => 12, _ => 15 };

    public double? WindLimit(WateringRules rules) => WindRule switch
    {
        WindRule.Own => OwnWindLimit,
        WindRule.None => null,
        _ => Type == ZoneType.Drip ? null : rules.WindLimit,
    };

    public bool MindsWind => WindRule == WindRule.Own || (WindRule == WindRule.Usual && Type != ZoneType.Drip);
}
