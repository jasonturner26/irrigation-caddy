using IrrigationCaddy.Application;
using IrrigationCaddy.Domain;
using Microsoft.EntityFrameworkCore;

namespace IrrigationCaddy.Infrastructure;

internal sealed class SettingsStore(AppDbContext db) : ISettingsStore
{
    public async Task<AppSettings> GetAsync(CancellationToken ct = default) =>
        await db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new AppSettings();

    public async Task<AppSettings> UpdateAsync(Action<AppSettings> change, CancellationToken ct = default)
    {
        var settings = await db.Settings.SingleOrDefaultAsync(ct);
        if (settings is null) db.Settings.Add(settings = new AppSettings());
        change(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }
}

internal sealed class ZoneStore(AppDbContext db) : IZoneStore
{
    public async Task<IReadOnlyList<Zone>> GetAllAsync(CancellationToken ct = default) =>
        await db.Zones.AsNoTracking().OrderBy(z => z.Number).ToListAsync(ct);

    public async Task ReplaceAllAsync(IReadOnlyList<Zone> zones, CancellationToken ct = default)
    {
        var existing = await db.Zones.ToDictionaryAsync(z => z.Number, ct);
        foreach (var zone in zones)
        {
            if (existing.Remove(zone.Number, out var old)) db.Entry(old).CurrentValues.SetValues(zone);
            else db.Zones.Add(zone);
        }
        db.Zones.RemoveRange(existing.Values);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class RunStore(AppDbContext db) : IRunStore
{
    public async Task AddAsync(WateringRun run, CancellationToken ct = default)
    {
        db.Runs.Add(run);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(WateringRun run, CancellationToken ct = default)
    {
        db.Runs.Update(run);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<WateringRun>> GetUnfinishedAsync(CancellationToken ct = default) =>
        await db.Runs.AsNoTracking().Where(r => r.Outcome == RunOutcome.Running).ToListAsync(ct);

    public async Task<IReadOnlyList<WateringRun>> GetRecentAsync(DateTime? beforeUtc, int take, CancellationToken ct = default)
    {
        var runs = db.Runs.AsNoTracking();
        if (beforeUtc is { } before) runs = runs.Where(r => r.StartedAtUtc < before);
        return await runs.OrderByDescending(r => r.StartedAtUtc).Take(take).ToListAsync(ct);
    }
}
