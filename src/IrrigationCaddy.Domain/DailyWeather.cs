namespace IrrigationCaddy.Domain;

/// <summary>What the weather was on one day in the garden's time zone. Kept, because reports look further back than any forecast.</summary>
public sealed class DailyWeather
{
    public required DateOnly Date { get; init; }
    public double Low { get; set; }
    public double High { get; set; }
    public double Rain { get; set; }
    /// <summary>The strongest hour.</summary>
    public double Wind { get; set; }
    public double? Gust { get; set; }
    /// <summary>How many mm well-watered grass lost.</summary>
    public double? Evapotranspiration { get; set; }
}
