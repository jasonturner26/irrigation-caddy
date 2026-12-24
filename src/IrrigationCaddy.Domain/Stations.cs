namespace IrrigationCaddy.Domain;

public sealed record StationSettings
{
    /// <summary>Takes the wind of now from the nearest airport's instruments rather than from a forecast.</summary>
    public bool UseNearby { get; init; } = true;
    /// <summary>The secret end of the address that the garden's own weather station sends to. Null for no station.</summary>
    public string? OwnKey { get; init; }
}

/// <summary>What the garden's own weather station measured in one hour.</summary>
public sealed class StationHour
{
    public required DateTime StartUtc { get; init; }
    /// <summary>mm in this hour.</summary>
    public double Rain { get; set; }
    /// <summary>mm since the station's own midnight, as last reported. Rain is the growth of this.</summary>
    public double? RainCounter { get; set; }
    /// <summary>The strongest reports, in km/h.</summary>
    public double? Wind { get; set; }
    public double? Gust { get; set; }
}
