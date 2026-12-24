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

    public async Task<IReadOnlyList<WateringRun>> GetSinceAsync(DateTime fromUtc, CancellationToken ct = default) =>
        await db.Runs.AsNoTracking().Where(r => r.StartedAtUtc >= fromUtc).OrderBy(r => r.StartedAtUtc).ToListAsync(ct);
}

internal sealed class QuickStartStore(AppDbContext db) : IQuickStartStore
{
    public async Task<IReadOnlyList<QuickStart>> GetAllAsync(CancellationToken ct = default) =>
        await db.QuickStarts.AsNoTracking().OrderBy(q => q.Name).ToListAsync(ct);

    public async Task AddAsync(QuickStart quickStart, CancellationToken ct = default)
    {
        db.QuickStarts.Add(quickStart);
        await db.SaveChangesAsync(ct);
    }

    public Task RemoveAsync(Guid id, CancellationToken ct = default) => db.QuickStarts.Where(q => q.Id == id).ExecuteDeleteAsync(ct);
}

internal sealed class ProgramStore(AppDbContext db) : IProgramStore
{
    public async Task<IReadOnlyList<WateringProgram>> GetAllAsync(CancellationToken ct = default) =>
        await db.Programs.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);

    public async Task SaveAsync(WateringProgram program, CancellationToken ct = default)
    {
        if (await db.Programs.SingleOrDefaultAsync(p => p.Id == program.Id, ct) is { } old) db.Entry(old).CurrentValues.SetValues(program);
        else db.Programs.Add(program);
        await db.SaveChangesAsync(ct);
    }

    public Task RemoveAsync(Guid id, CancellationToken ct = default) => db.Programs.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
}

internal sealed class ProgramRunStore(AppDbContext db) : IProgramRunStore
{
    private IQueryable<ProgramRun> Runs => db.ProgramRuns.AsNoTracking();

    public Task<ProgramRun?> GetAsync(Guid id, CancellationToken ct = default) => Runs.SingleOrDefaultAsync(r => r.Id == id, ct);

    public Task<ProgramRun?> FindAsync(Guid programId, DateTime plannedAtUtc, CancellationToken ct = default) =>
        Runs.SingleOrDefaultAsync(r => r.ProgramId == programId && r.PlannedAtUtc == plannedAtUtc, ct);

    public async Task<IReadOnlyList<ProgramRun>> GetOpenAsync(CancellationToken ct = default) =>
        await Runs.Where(r => r.State == ProgramRunState.Waiting || r.State == ProgramRunState.Running).OrderBy(r => r.PlannedAtUtc).ToListAsync(ct);

    public async Task<IReadOnlyList<ProgramRun>> GetRecentAsync(DateTime beforeUtc, int take, CancellationToken ct = default) =>
        await Runs.Where(r => r.PlannedAtUtc < beforeUtc).OrderByDescending(r => r.PlannedAtUtc).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<ProgramRun>> GetPlannedAfterAsync(DateTime utc, CancellationToken ct = default) =>
        await Runs.Where(r => r.PlannedAtUtc > utc).ToListAsync(ct);

    public async Task AddAsync(ProgramRun run, CancellationToken ct = default)
    {
        db.ProgramRuns.Add(run);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    public async Task UpdateAsync(ProgramRun run, CancellationToken ct = default)
    {
        db.ProgramRuns.Update(run);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    public Task RemoveAsync(Guid id, CancellationToken ct = default) => db.ProgramRuns.Where(r => r.Id == id).ExecuteDeleteAsync(ct);
}

internal sealed class UserStore(AppDbContext db) : IUserStore
{
    public async Task<IReadOnlyList<User>> GetAllAsync(CancellationToken ct = default) => await db.Users.AsNoTracking().ToListAsync(ct);

    public async Task SetAlertsAsync(Guid id, AlertChoices alerts, CancellationToken ct = default)
    {
        if (await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct) is not { } user) return;
        user.Alerts = alerts;
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class DailyWeatherStore(AppDbContext db) : IDailyWeatherStore
{
    public async Task<IReadOnlyList<DailyWeather>> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.Weather.AsNoTracking().Where(w => w.Date >= from && w.Date <= to).OrderBy(w => w.Date).ToListAsync(ct);

    public async Task SaveAsync(IReadOnlyList<DailyWeather> days, CancellationToken ct = default)
    {
        if (days.Count == 0) return;
        var first = days.Min(d => d.Date);
        var known = await db.Weather.Where(w => w.Date >= first).ToDictionaryAsync(w => w.Date, ct);
        foreach (var day in days)
        {
            if (known.TryGetValue(day.Date, out var old)) db.Entry(old).CurrentValues.SetValues(day);
            else db.Weather.Add(day);
        }
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class StationStore(AppDbContext db) : IStationStore
{
    public async Task<IReadOnlyList<StationHour>> GetSinceAsync(DateTime utc, CancellationToken ct = default) =>
        await db.StationHours.AsNoTracking().Where(h => h.StartUtc >= utc).OrderBy(h => h.StartUtc).ToListAsync(ct);

    public async Task SaveAsync(StationHour hour, CancellationToken ct = default)
    {
        if (await db.StationHours.FindAsync([hour.StartUtc], ct) is { } old) db.Entry(old).CurrentValues.SetValues(hour);
        else db.StationHours.Add(hour);
        await db.SaveChangesAsync(ct);
    }
}
