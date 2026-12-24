using IrrigationCaddy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace IrrigationCaddy.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private const string SettingsKey = "Id";

    public DbSet<User> Users => Set<User>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<WateringRun> Runs => Set<WateringRun>();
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
            e.Property(u => u.Name).UseCollation("NOCASE");
            e.HasIndex(u => u.Name).IsUnique();
        });
        model.Entity<Zone>(e =>
        {
            e.HasKey(z => z.Number);
            e.Property(z => z.Number).ValueGeneratedNever();
        });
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

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
