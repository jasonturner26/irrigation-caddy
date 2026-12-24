using System.Text.Json;
using IrrigationCaddy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace IrrigationCaddy.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private const string SettingsKey = "Id";

    public DbSet<User> Users => Set<User>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<WateringRun> Runs => Set<WateringRun>();
    public DbSet<QuickStart> QuickStarts => Set<QuickStart>();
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
            e.HasIndex(u => u.Email).IsUnique();
        });
        model.Entity<Zone>(e =>
        {
            e.HasKey(z => z.Number);
            e.Property(z => z.Number).ValueGeneratedNever();
        });
        model.Entity<QuickStart>().Property(q => q.Zones).HasConversion(new JsonConverter<List<ZoneRun>>(), JsonComparer<List<ZoneRun>>());
        model.Entity<WateringRun>(e =>
        {
            e.HasIndex(r => r.StartedAtUtc);
            e.HasIndex(r => r.Outcome);
        });
        // One row only.
        model.Entity<AppSettings>(e =>
        {
            e.Property<int>(SettingsKey).ValueGeneratedNever();
            e.HasKey(SettingsKey);
        });
    }

    /// <summary>For small lists that are only ever read and written whole.</summary>
    private sealed class JsonConverter<T>() : ValueConverter<T, string>(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web), v => JsonSerializer.Deserialize<T>(v, JsonSerializerOptions.Web)!);

    private static ValueComparer<T> JsonComparer<T>() => new(
        (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Web) == JsonSerializer.Serialize(b, JsonSerializerOptions.Web),
        v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web).GetHashCode(),
        v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!);

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
