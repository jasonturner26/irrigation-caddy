using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Api;

public sealed record ReadingEdit(double? Moisture);

/// <summary>Only this much is known without weather.</summary>
public record SoilView(int Zone)
{
    public bool Known => this is KnownSoil;
}

/// <param name="Moisture">0 to 1.</param>
/// <param name="DryAt">The moisture at which plants begin to suffer.</param>
/// <param name="DryInDays">Days until it needs water, or null if that is beyond the forecast.</param>
/// <param name="PartMinutes">How long it can water before water runs off, or null for as long as it likes.</param>
/// <param name="Ahead">The moisture on each coming day if nothing waters.</param>
public sealed record KnownSoil(
    int Zone, double Moisture, double DryAt, int? DryInDays, int MinutesToFill, int? PartMinutes, DateTime? CheckedAtUtc,
    IReadOnlyList<SoilDay> History, IReadOnlyList<double> Ahead) : SoilView(Zone);

public static class SoilEndpoints
{
    private const int DaysAhead = 7;

    public static void MapSoil(this RouteGroupBuilder api)
    {
        api.MapGet("/soil", async (SoilService service, IZoneStore zones, CancellationToken ct) => 
            (await ViewAsync(service, zones, ct)).Select(s => (object)s)).ForKeys(KeyPower.Read);

        api.MapPut("/soil/{zone:int}/reading", async (int zone, ReadingEdit edit, GardenEditor garden) =>
        {
            await garden.SaveReadingAsync(zone, edit.Moisture);
            return Results.NoContent();
        });
    }

    public static async Task<IReadOnlyList<SoilView>> ViewAsync(SoilService service, IZoneStore zones, CancellationToken ct)
    {
        var soil = await service.LoadAsync(ct);
        return [.. (await zones.GetAllAsync(ct)).Where(z => z.InUse).Select(z =>
        {
            if (soil.Missing(z.Number) is not { } missing) return new SoilView(z.Number);
            var figures = SoilFigures.For(z);
            var ahead = Enumerable.Range(1, DaysAhead).Select(d => soil.Ahead(z.Number, missing, soil.NowUtc, soil.NowUtc.AddDays(d))).ToList();
            var dry = missing >= figures.Trigger ? 0 : ahead.FindIndex(m => m >= figures.Trigger) + 1;
            return new KnownSoil(
                z.Number,
                Moisture: 1 - missing / figures.Capacity,
                DryAt: 1 - figures.Trigger / figures.Capacity,
                DryInDays: missing < figures.Trigger && dry == 0 ? null : dry,
                MinutesToFill: (int)Math.Round(missing / figures.Efficiency / z.RateOrTypical * 60),
                figures.PartMinutes,
                z.Ground.Reading?.AtUtc,
                soil.History(z.Number)!,
                [.. ahead.Select(m => 1 - m / figures.Capacity)]);
        })];
    }
}
