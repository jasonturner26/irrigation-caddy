using System.Net;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Infrastructure.Alerts;
using IrrigationCaddy.Infrastructure.Mqtt;
using IrrigationCaddy.Infrastructure.Weather;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IrrigationCaddy.Infrastructure;

public static class InfrastructureServices
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string databasePath)
    {
        services
            .AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={databasePath}"))
            .AddScoped<ISettingsStore, SettingsStore>()
            .AddScoped<IZoneStore, ZoneStore>()
            .AddScoped<IRunStore, RunStore>()
            .AddScoped<IQuickStartStore, QuickStartStore>()
            .AddScoped<IProgramStore, ProgramStore>()
            .AddScoped<IProgramRunStore, ProgramRunStore>()
            .AddScoped<IDailyWeatherStore, DailyWeatherStore>()
            .AddScoped<IStationStore, StationStore>()
            .AddScoped<IUserStore, UserStore>();

        // One client for the life of the app; its connections are renewed so that address changes are noticed.
        services.AddSingleton(_ =>
        {
            var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10), AutomaticDecompression = DecompressionMethods.All })
            {
                Timeout = TimeSpan.FromSeconds(20),
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("irrigation-caddy (self-hosted garden watering)");
            return new WebReader(http);
        });
        services.AddSingleton<OpenMeteo>().AddSingleton<OpenWeather>()
            .AddSingleton<IWeatherSource>(p => p.GetRequiredService<OpenMeteo>())
            .AddSingleton<IWeatherSource>(p => p.GetRequiredService<OpenWeather>())
            .AddSingleton<IPlaceFinder>(p => p.GetRequiredService<OpenMeteo>())
            .AddSingleton<IWeatherKeyChecker>(p => p.GetRequiredService<OpenWeather>())
            .AddSingleton<INearbyStations, AirportStations>()
            .AddSingleton<IWarningSource, CanadianWarnings>()
            .AddSingleton<IWarningSource, AmericanWarnings>();

        services.AddSingleton<IAlertRoute, NtfyRoute>().AddSingleton<IAlertRoute, PushRoute>().AddSingleton<IAlertRoute, MailRoute>().AddSingleton<IAlertRoute, WebhookRoute>()
            .AddSingleton<ICheckIn, CheckIn>();
        services.AddHostedService<MqttMonitor>();
        return services;
    }
}
