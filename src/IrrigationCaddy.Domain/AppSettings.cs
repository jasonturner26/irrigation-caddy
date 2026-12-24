namespace IrrigationCaddy.Domain;

public enum UnitSystem { Metric, Imperial }
public enum ClockFormat { Hours24, Hours12 }

public sealed class AppSettings
{
    public UnitSystem Units { get; set; } = UnitSystem.Metric;
    public ClockFormat ClockFormat { get; set; } = ClockFormat.Hours24;
    /// <summary>IANA name, such as "Europe/Paris".</summary>
    public string TimeZone { get; set; } = "Etc/UTC";
    /// <summary>The longest any zone may run at once. The controller can't be trusted to apply its own limit.</summary>
    public int MaxRunMinutes { get; set; } = 60;
    /// <summary>Keeps the controller switched off and refuses every start.</summary>
    public bool WinterMode { get; set; }
    public bool KeepControllerClockCorrect { get; set; } = true;
    public string? ControllerAddress { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceName { get; set; }
    /// <summary>Optional. Weather works without it.</summary>
    public string? OpenWeatherKey { get; set; }
    public WateringRules Rules { get; set; } = new();
    /// <summary>No program starts before this time.</summary>
    public DateTime? ProgramsPausedUntilUtc { get; set; }
    /// <summary>When programs were last checked, so that a start missed while the app was off can be told.</summary>
    public DateTime? ProgramsCheckedAtUtc { get; set; }
    /// <summary>Optional. What 1000 litres cost, in <see cref="Currency"/>.</summary>
    public double? WaterPrice { get; set; }
    /// <summary>A code of three letters, such as "EUR".</summary>
    public string? Currency { get; set; }
    /// <summary>The first day of the last month that began with a summary of the one before.</summary>
    public DateOnly? SummarizedUpTo { get; set; }
    public DeliverySettings Delivery { get; set; } = new();
    public StationSettings Stations { get; set; } = new();
    public HomeAssistantSettings HomeAssistant { get; set; } = new();
}
