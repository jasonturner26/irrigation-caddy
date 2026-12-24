using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Api;

public sealed record ReadingEdit(double? Moisture);

public static class SoilEndpoints
{
    private const int DaysAhead = 7;

    public static void MapSoil(this RouteGroupBuilder api)
    {
        api.MapGet("/soil", async (SoilService service, IZoneStore zones, CancellationToken ct) =>
        {
            var soil = await service.LoadAsync(ct);
            return (await zones.GetAllAsync(ct)).Where(z => z.InUse).Select(z =>
            {
                var figures = SoilFigures.For(z);
                var history = soil.History(z.Number);
                if (soil.Missing(z.Number) is not { } missing) return new { zone = z.Number, known = false } as object;
                var ahead = Enumerable.Range(1, DaysAhead).Select(d => soil.Ahead(z.Number, missing, soil.NowUtc, soil.NowUtc.AddDays(d))).ToList();
                var dry = missing >= figures.Trigger ? 0 : ahead.FindIndex(m => m >= figures.Trigger) + 1;
                return new
                {
                    zone = z.Number,
                    known = true,
                    moisture = 1 - missing / figures.Capacity,
                    dryAt = 1 - figures.Trigger / figures.Capacity,
                    // Days until it needs water, or null if not within the forecast.
                    dryInDays = missing < figures.Trigger && dry == 0 ? (int?)null : dry,
                    minutesToFill = (int)Math.Round(missing / figures.Efficiency / z.RateOrTypical * 60),
                    figures.PartMinutes,
                    checkedAtUtc = z.Ground.Reading?.AtUtc,
                    history,
                    ahead = ahead.Select(m => 1 - m / figures.Capacity),
                };
            });
        });

        api.MapPut("/soil/{zone:int}/reading", async (int zone, ReadingEdit edit, IZoneStore store, TimeProvider time) =>
        {
            if (edit.Moisture is < 0 or > 1) throw new InvalidInputException("Moisture must be 0 to 1.");
            var zones = await store.GetAllAsync();
            if (zones.FirstOrDefault(z => z.Number == zone) is not { } found) return Results.NotFound();
            found.Ground = found.Ground with { Reading = edit.Moisture is { } m ? new SoilReading(time.GetUtcNow().UtcDateTime, m) : null };
            await store.ReplaceAllAsync(zones);
            return Results.NoContent();
        });
    }
}
