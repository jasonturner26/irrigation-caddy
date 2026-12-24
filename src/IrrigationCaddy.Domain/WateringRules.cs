namespace IrrigationCaddy.Domain;

public enum WhenWindy
{
    /// <summary>Waits for calmer weather until the program's own deadline.</summary>
    Wait,
    Skip,
}

/// <summary>When programs hold back. Null switches a limit off. Runs started by hand ignore all of these.</summary>
public sealed record WateringRules
{
    /// <summary>km/h, for zones that don't have their own limit. Drip has none.</summary>
    public double? WindLimit { get; init; } = 25;
    public double? GustLimit { get; init; } = 40;
    public WhenWindy WhenWindy { get; init; }
    /// <summary>Skips after this many mm in the last 24 hours.</summary>
    public double? RecentRain { get; init; } = 5;
    /// <summary>Skips when this many mm are likely in the next 24 hours.</summary>
    public double? ComingRain { get; init; } = 5;
    /// <summary>Skips when it gets this cold (°C) within 6 hours.</summary>
    public double? Freeze { get; init; } = 2;

    /// <summary>Scales every program, for example during a drought.</summary>
    public int WaterPercent { get; init; } = 100;
    /// <summary>mm that grass loses on a hot summer day here. Seasonal programs give all their minutes then.</summary>
    public double PeakNeed { get; init; } = 6;

    /// <summary>Local watering rules: days on which watering is allowed.</summary>
    public IReadOnlyList<DayOfWeek> AllowedDays { get; init; } = Enum.GetValues<DayOfWeek>();
    public DayParity AllowedParity { get; init; }
    /// <summary>Local watering rules: no watering between these times, on any day. Both or neither.</summary>
    public TimeOnly? NotFrom { get; init; }
    public TimeOnly? NotUntil { get; init; }

    public string? Validate()
    {
        if (WindLimit is < 1 or > 150 || GustLimit is < 1 or > 200) return "That wind limit isn't sensible.";
        if (RecentRain is < 0.1 or > 200 || ComingRain is < 0.1 or > 200) return "A rain limit must be 0.1 to 200 mm.";
        if (Freeze is < -30 or > 20) return "The frost limit must be -30 to 20 °C.";
        if (WaterPercent is < 10 or > 200) return "The share of the usual water must be 10 to 200%.";
        if (PeakNeed is < 1 or > 20) return "The need on a hot day must be 1 to 20 mm.";
        if (AllowedDays is not { Count: > 0 }) return "Allow watering on at least one day.";
        if (NotFrom is null != NotUntil is null || (NotFrom is not null && NotFrom == NotUntil)) return "Give both times for when watering isn't allowed.";
        return null;
    }

    public bool Allows(DateTime local) =>
        AllowedDays.Contains(local.DayOfWeek)
        && (AllowedParity == DayParity.Any || local.Day % 2 == (AllowedParity == DayParity.Odd ? 1 : 0))
        && !(NotFrom is { } from && NotUntil is { } until && TimeOnly.FromDateTime(local).IsBetween(from, until));
}
