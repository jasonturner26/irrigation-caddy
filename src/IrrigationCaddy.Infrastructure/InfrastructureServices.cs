using IrrigationCaddy.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IrrigationCaddy.Infrastructure;

public static class InfrastructureServices
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string databasePath) => services
        .AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={databasePath}"))
        .AddScoped<ISettingsStore, SettingsStore>()
        .AddScoped<IZoneStore, ZoneStore>()
        .AddScoped<IRunStore, RunStore>();
}
