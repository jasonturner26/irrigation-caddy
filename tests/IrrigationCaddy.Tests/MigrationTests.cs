using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class MigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Updating_from_the_first_version_keeps_everything()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync("Initial", Ct);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Users (Id, Name, PasswordHash, SecurityStamp, CreatedAtUtc) VALUES
                ('A0000000-0000-0000-0000-000000000001', 'Ann', 'x', 's', '2026-01-01'), ('A0000000-0000-0000-0000-000000000002', 'Bo', 'x', 's', '2026-01-01');
            INSERT INTO Zones (Number, Name, InUse, DefaultMinutes) VALUES (1, 'Lawn', 1, 12);
            INSERT INTO Settings (Id, Units, ClockFormat, TimeZone, MaxRunMinutes, WinterMode, KeepControllerClockCorrect, ControllerType, ControllerAddress)
                VALUES (0, 'Metric', 'Hours24', 'Etc/UTC', 45, 0, 1, 'irrigation-caddy', '192.168.1.50');
            """, Ct);
        await db.Database.MigrateAsync(Ct);

        Assert.Equal(["Ann", "Bo"], (await db.Users.OrderBy(u => u.Name).ToListAsync(Ct)).Select(u => u.Email)); // they can still sign in
        Assert.All(await db.Users.ToListAsync(Ct), u => Assert.Contains(AlertKind.Problem, u.Alerts.Kinds));
        var zone = await db.Zones.SingleAsync(Ct);
        Assert.Equal(("Lawn", 12, ZoneType.Spray), (zone.Name, zone.DefaultMinutes, zone.Type));
        var settings = await db.Settings.SingleAsync(Ct);
        Assert.Equal(("192.168.1.50", 45, null), (settings.ControllerAddress, settings.MaxRunMinutes, settings.PlaceName));
        Assert.Equal((WindRule.Usual, 25), (zone.WindRule, settings.Rules.WindLimit));
        Assert.Equal((SoilType.Loam, 100), (zone.Ground.Soil, zone.Ground.NeedPercent));
        Assert.Equal(DeliverySettings.PublicNtfy, settings.Delivery.NtfyServer);
        Assert.True(settings.Stations.UseNearby);
        Assert.Equal((null, 1883), (settings.HomeAssistant.Host, settings.HomeAssistant.Port));
    }
}
