using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application;

public interface ISettingsStore
{
    Task<AppSettings> GetAsync(CancellationToken ct = default);
    Task<AppSettings> UpdateAsync(Action<AppSettings> change, CancellationToken ct = default);
}

public interface IZoneStore
{
    Task<IReadOnlyList<Zone>> GetAllAsync(CancellationToken ct = default);
    /// <summary>Adds, updates and removes zones so that the store matches the list.</summary>
    Task ReplaceAllAsync(IReadOnlyList<Zone> zones, CancellationToken ct = default);
}

public interface IRunStore
{
    Task AddAsync(WateringRun run, CancellationToken ct = default);
    Task UpdateAsync(WateringRun run, CancellationToken ct = default);
    Task<IReadOnlyList<WateringRun>> GetUnfinishedAsync(CancellationToken ct = default);
    Task<IReadOnlyList<WateringRun>> GetRecentAsync(DateTime? beforeUtc, int take, CancellationToken ct = default);
    /// <summary>Runs that started at or after a time, oldest first.</summary>
    Task<IReadOnlyList<WateringRun>> GetSinceAsync(DateTime fromUtc, CancellationToken ct = default);
}

public interface IQuickStartStore
{
    Task<IReadOnlyList<QuickStart>> GetAllAsync(CancellationToken ct = default);
    Task AddAsync(QuickStart quickStart, CancellationToken ct = default);
    Task RemoveAsync(Guid id, CancellationToken ct = default);
}

public interface IProgramStore
{
    Task<IReadOnlyList<WateringProgram>> GetAllAsync(CancellationToken ct = default);
    /// <summary>Adds the program, or replaces the one with its id.</summary>
    Task SaveAsync(WateringProgram program, CancellationToken ct = default);
    Task RemoveAsync(Guid id, CancellationToken ct = default);
}

public interface IProgramRunStore
{
    Task<ProgramRun?> GetAsync(Guid id, CancellationToken ct = default);
    Task<ProgramRun?> FindAsync(Guid programId, DateTime plannedAtUtc, CancellationToken ct = default);
    /// <summary>Waiting and running ones, in planned order.</summary>
    Task<IReadOnlyList<ProgramRun>> GetOpenAsync(CancellationToken ct = default);
    /// <summary>Newest first, leaving out starts still to come.</summary>
    Task<IReadOnlyList<ProgramRun>> GetRecentAsync(DateTime beforeUtc, int take, CancellationToken ct = default);
    Task<IReadOnlyList<ProgramRun>> GetPlannedAfterAsync(DateTime utc, CancellationToken ct = default);
    Task AddAsync(ProgramRun run, CancellationToken ct = default);
    Task UpdateAsync(ProgramRun run, CancellationToken ct = default);
    Task RemoveAsync(Guid id, CancellationToken ct = default);
}

public interface IDailyWeatherStore
{
    Task<IReadOnlyList<DailyWeather>> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Adds the days, or replaces what was known about them.</summary>
    Task SaveAsync(IReadOnlyList<DailyWeather> days, CancellationToken ct = default);
}

public interface IStationStore
{
    /// <summary>In order.</summary>
    Task<IReadOnlyList<StationHour>> GetSinceAsync(DateTime utc, CancellationToken ct = default);
    /// <summary>Adds the hour, or replaces what was known about it.</summary>
    Task SaveAsync(StationHour hour, CancellationToken ct = default);
}

public interface IUserStore
{
    Task<IReadOnlyList<User>> GetAllAsync(CancellationToken ct = default);
    Task SetAlertsAsync(Guid id, AlertChoices alerts, CancellationToken ct = default);
}

/// <summary>Pushes the latest state to open browsers.</summary>
public interface ISnapshotPublisher
{
    Task PublishAsync(Watering.Snapshot snapshot, CancellationToken ct = default);
}
