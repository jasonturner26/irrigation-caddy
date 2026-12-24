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
}

/// <summary>Pushes the latest state to open browsers.</summary>
public interface ISnapshotPublisher
{
    Task PublishAsync(Watering.Snapshot snapshot, CancellationToken ct = default);
}
