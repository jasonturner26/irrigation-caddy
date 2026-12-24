using System.Text.Json;
using IrrigationCaddy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace IrrigationCaddy.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private const string SettingsKey = "Id";

    public DbSet<User> Users => Set<User>();
    public DbSet<AccessKey> AccessKeys => Set<AccessKey>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<WateringRun> Runs => Set<WateringRun>();
    public DbSet<QuickStart> QuickStarts => Set<QuickStart>();
    public DbSet<WateringProgram> Programs => Set<WateringProgram>();
    public DbSet<ProgramRun> ProgramRuns => Set<ProgramRun>();
    public DbSet<DailyWeather> Weather => Set<DailyWeather>();
    public DbSet<StationHour> StationHours => Set<StationHour>();
    public DbSet<AppSettings> Settings => Set<AppSettings>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(e =>
        {
            e.Property(u => u.Email).UseCollation("NOCASE");
            e.Property(u => u.Name).UseCollation("NOCASE");
            AsJson(e.Property(u => u.Alerts));
            e.HasIndex(u => u.Email).IsUnique();
        });
        model.Entity<AccessKey>(e =>
        {
            e.HasIndex(k => k.Hash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(k => k.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Zone>(e =>
        {
            e.HasKey(z => z.Number);
            e.Property(z => z.Number).ValueGeneratedNever();
            AsJson(e.Property(z => z.Ground));
        });
        AsJson(model.Entity<QuickStart>().Property(q => q.Zones));
        model.Entity<WateringProgram>(e =>
        {
            e.Property(p => p.Id).ValueGeneratedNever();
            AsJson(e.Property(p => p.Zones));
            AsJson(e.Property(p => p.Days));
            AsJson(e.Property(p => p.StartTimes));
        });
        model.Entity<ProgramRun>(e =>
        {
            AsJson(e.Property(r => r.Zones));
            e.HasIndex(r => r.PlannedAtUtc);
            e.HasIndex(r => r.State);
            // Only one run per start, whatever goes wrong.
            e.HasIndex(r => new { r.ProgramId, r.PlannedAtUtc }).IsUnique();
        });
        model.Entity<WateringRun>(e =>
        {
            e.HasIndex(r => r.StartedAtUtc);
            e.HasIndex(r => r.Outcome);
        });
        model.Entity<DailyWeather>(e =>
        {
            e.HasKey(w => w.Date);
            e.Property(w => w.Date).ValueGeneratedNever();
        });
        model.Entity<StationHour>(e =>
        {
            e.HasKey(h => h.StartUtc);
            e.Property(h => h.StartUtc).ValueGeneratedNever();
        });
        // One row only.
        model.Entity<AppSettings>(e =>
        {
            e.Property<int>(SettingsKey).ValueGeneratedNever();
            e.HasKey(SettingsKey);
            AsJson(e.Property(s => s.Rules));
            AsJson(e.Property(s => s.Delivery));
            AsJson(e.Property(s => s.HomeAssistant));
            AsJson(e.Property(s => s.Stations));
        });
    }

    /// <summary>For small values that are only ever read and written whole. New properties need no migration.</summary>
    private static void AsJson<T>(PropertyBuilder<T> property) => property.HasConversion(new JsonConverter<T>(), JsonComparer<T>());

    private sealed class JsonConverter<T>() : ValueConverter<T, string>(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web), v => JsonSerializer.Deserialize<T>(v, JsonSerializerOptions.Web)!);

    private static ValueComparer<T> JsonComparer<T>() => new(
        (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Web) == JsonSerializer.Serialize(b, JsonSerializerOptions.Web),
        v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web).GetHashCode(),
        v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!);

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
