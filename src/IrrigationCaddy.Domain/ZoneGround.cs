namespace IrrigationCaddy.Domain;

public enum Plant { Lawn, Vegetables, Flowers, Shrubs, Trees }
public enum SoilType { Sand, SandyLoam, Loam, ClayLoam, Clay }
public enum Sun { Full, Part, Shade }
public enum Slope { Flat, Gentle, Steep }

/// <param name="Moisture">0 for as dry as plants can get it, 1 for as much as the soil can hold.</param>
public sealed record SoilReading(DateTime AtUtc, double Moisture);

/// <summary>
/// What grows in a zone and in what. The figures come from FAO's guide to crop water needs (Irrigation and
/// Drainage Paper 56), rounded for gardens.
/// </summary>
public sealed record ZoneGround
{
    /// <summary>Null for the usual one for the zone's type.</summary>
    public Plant? Plant { get; init; }
    public SoilType Soil { get; init; } = SoilType.Loam;
    public Sun Sun { get; init; }
    public Slope Slope { get; init; }
    /// <summary>Null for what is usual for the plant.</summary>
    public int? RootDepthCm { get; init; }
    /// <summary>For fine-tuning: over 100 dries the estimate out faster.</summary>
    public int NeedPercent { get; init; } = 100;
    /// <summary>Someone checked the soil. The estimate goes on from there.</summary>
    public SoilReading? Reading { get; init; }

    public string? Validate() =>
        RootDepthCm is < 5 or > 200 ? "Roots can be 5 to 200 cm deep."
        : NeedPercent is < 20 or > 300 ? "The water need can be 20 to 300%."
        : null;
}

/// <summary>What <see cref="ZoneGround"/> means in figures.</summary>
/// <param name="Capacity">mm of water that the roots can reach.</param>
/// <param name="Trigger">mm that may be missing before plants suffer.</param>
/// <param name="Need">How much the plants use, as a share of what well-watered grass loses.</param>
/// <param name="Efficiency">The share of the water that ends up at the roots.</param>
/// <param name="PartMinutes">How long the zone can water before it runs off, or null if it never does.</param>
public sealed record SoilFigures(double Capacity, double Trigger, double Need, double Efficiency, int? PartMinutes)
{
    public static SoilFigures For(Zone zone)
    {
        var g = zone.Ground;
        var plant = g.Plant ?? (zone.Type == ZoneType.Drip ? Plant.Flowers : Plant.Lawn);
        var (root, missing, need) = plant switch
        {
            Plant.Lawn => (15, 0.5, 0.8),
            Plant.Vegetables => (30, 0.35, 1.0),
            Plant.Flowers => (25, 0.4, 0.8),
            Plant.Shrubs => (40, 0.5, 0.5),
            _ => (60, 0.5, 0.5),
        };
        // mm of usable water per metre of soil, and mm an hour that sink in.
        var (holds, sinks) = g.Soil switch
        {
            SoilType.Sand => (80, 35.0),
            SoilType.SandyLoam => (120, 25.0),
            SoilType.Loam => (160, 15.0),
            SoilType.ClayLoam => (170, 10.0),
            _ => (150, 6.0),
        };
        // mm that can stand on the surface before it runs off.
        var (sinkShare, stands) = g.Slope switch { Slope.Flat => (1, 6.0), Slope.Gentle => (0.75, 4.0), _ => (0.5, 2.0) };
        var capacity = holds * (g.RootDepthCm ?? root) / 100.0;
        var sun = g.Sun switch { Sun.Full => 1, Sun.Part => 0.75, _ => 0.5 };
        var surplus = zone.RateOrTypical - sinks * sinkShare;
        return new SoilFigures(capacity, capacity * missing, need * sun * g.NeedPercent / 100, zone.Type == ZoneType.Drip ? 0.9 : 0.75,
            zone.Type == ZoneType.Drip || surplus <= 0 ? null : Math.Max(3, (int)(stands / surplus * 60)));
    }
}
