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

/// <summary>Pushes the latest state to open browsers.</summary>
public interface ISnapshotPublisher
{
    Task PublishAsync(Watering.Snapshot snapshot, CancellationToken ct = default);
}
