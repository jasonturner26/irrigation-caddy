namespace IrrigationCaddy.Domain;

public enum ProgramKind
{
    /// <summary>Every zone runs for the minutes given.</summary>
    Minutes,
    /// <summary>Every zone gets a depth of water per week. The app works out the minutes and counts rain towards it.</summary>
    WeeklyTarget,
    /// <summary>Zones run only when their soil is getting dry, and long enough to fill it up.</summary>
    ByNeed,
}

/// <param name="Minutes">Used by <see cref="ProgramKind.Minutes"/>.</param>
/// <param name="WeeklyMillimetres">Used by <see cref="ProgramKind.WeeklyTarget"/>.</param>
public sealed record ProgramZone(int Zone, int Minutes, double WeeklyMillimetres = 0);

/// <summary>A program that the app itself runs, so it can take the weather into account.</summary>
public sealed class WateringProgram
{
    public const int MaxNameLength = 40;
    public const int SplitBySoil = -1;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public ProgramKind Kind { get; set; }
    /// <summary>In watering order.</summary>
    public List<ProgramZone> Zones { get; set; } = [];

    /// <summary>Weekdays it may start on. <see cref="Parity"/> and <see cref="EveryNDays"/> narrow these further.</summary>
    public List<DayOfWeek> Days { get; set; } = [];
    public DayParity Parity { get; set; }
    /// <summary>0 or 1 for every day, otherwise counted from <see cref="CountFrom"/>.</summary>
    public int EveryNDays { get; set; }
    public DateOnly CountFrom { get; set; }
    public List<TimeOnly> StartTimes { get; set; } = [];
    /// <summary>First and last date, both optional.</summary>
    public DateOnly? From { get; set; }
    public DateOnly? Until { get; set; }
    /// <summary>Skips every start before this date.</summary>
    public DateOnly? PausedUntil { get; set; }

    /// <summary>A run that has to wait, for example for wind, is dropped at this time of day.</summary>
    public TimeOnly KeepTryingUntil { get; set; } = new(21, 0);
    public bool UseWeather { get; set; } = true;
    /// <summary>The minutes are meant for the height of summer. They shrink when plants need less.</summary>
    public bool Seasonal { get; set; }
    /// <summary>Notes what it would do, without watering.</summary>
    public bool Rehearsal { get; set; }
    public int RestSeconds { get; set; }
    /// <summary>Splits longer runs into parts of this many minutes so that the water sinks in. 0 for never, and
    /// <see cref="SplitBySoil"/> for what each zone's soil and slope take.</summary>
    public int SplitMinutes { get; set; }
    /// <summary>The least time between two parts in the same zone.</summary>
    public int SoakMinutes { get; set; } = 30;

    public string? Validate(IReadOnlyCollection<int> zones, int maxMinutes)
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength) return $"Enter a name of up to {MaxNameLength} characters.";
        if (Zones.Count == 0) return "Choose at least one zone.";
        if (Zones.Select(z => z.Zone).Distinct().Count() != Zones.Count) return "A zone is listed twice.";
        if (Zones.Any(z => !zones.Contains(z.Zone))) return "One of the zones doesn't exist.";
        if (Kind == ProgramKind.Minutes && Zones.Any(z => z.Minutes < 1 || z.Minutes > maxMinutes)) return $"Each zone can run for 1 to {maxMinutes} minutes.";
        if (Kind == ProgramKind.WeeklyTarget && Zones.Any(z => z.WeeklyMillimetres is <= 0 or > 200)) return "Each zone needs a weekly amount, up to 200 mm.";
        if (Days.Count == 0) return "Choose at least one day.";
        if (StartTimes.Count is < 1 or > 12 || StartTimes.Distinct().Count() != StartTimes.Count) return "Give 1 to 12 different start times.";
        if (EveryNDays is < 0 or > 60) return "The interval must be 1 to 60 days.";
        if (EveryNDays > 1 && Parity != DayParity.Any) return "Choose either odd or even dates or an interval, not both.";
        if (From > Until) return "The last date is before the first.";
        if (RestSeconds is < 0 or > 3600) return "A rest can be up to 60 minutes.";
        if (SplitMinutes is < SplitBySoil or > 240 || SoakMinutes is < 0 or > 60) return "Parts can be up to 240 minutes and soaking up to 60.";
        return null;
    }

    public bool RunsOn(DateOnly date) =>
        Days.Contains(date.DayOfWeek)
        && (Parity == DayParity.Any || date.Day % 2 == (Parity == DayParity.Odd ? 1 : 0))
        && (EveryNDays <= 1 || Math.Abs(date.DayNumber - CountFrom.DayNumber) % EveryNDays == 0)
        && !(date < From) && !(date > Until) && !(date < PausedUntil);

    /// <summary>How often it starts in an ordinary week, which spreads a weekly target.</summary>
    public double StartsPerWeek =>
        Math.Max(0.25, Days.Distinct().Count() * StartTimes.Count / (double)Math.Max(1, EveryNDays) / (Parity == DayParity.Any ? 1 : 2));
}
