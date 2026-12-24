using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Controllers.IrrigationCaddy;
using IrrigationCaddy.Application.Watering;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>Runs the whole app on a clock that tests move, with stand-ins for the controller, the weather and the alerts.</summary>
public abstract class AppTests : IDisposable
{
    private sealed class FakeFactory(FakeCaddy device, TimeProvider time) : IControllerFactory
    {
        public bool IsSimulator => false;
        public IIrrigationController Connect(string address) =>
            new IrrigationCaddyController(new HttpClient(device, disposeHandler: false) { BaseAddress = new Uri("http://caddy/") }, time);
    }

    protected const string Password = "correct horse";
    protected readonly string _folder = Directory.CreateTempSubdirectory("irrigation-tests").FullName;
    protected readonly SkippingTime _time = new();
    protected readonly FakeWeather _weather;
    protected readonly FakeCaddy _device;
    protected readonly FakeRoute _alerts = new();
    protected readonly WebApplicationFactory<Program> _app;
    protected readonly HttpClient _client;
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected AppTests()
    {
        _device = new FakeCaddy(_time);
        _weather = new FakeWeather(_time);
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("DataFolder", _folder)
            .UseSetting("Logging:LogLevel:Default", "None")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "None")
            .UseSetting("Logging:LogLevel:Microsoft.Hosting.Lifetime", "None")
            .ConfigureTestServices(s =>
            {
                foreach (var monitor in s.Where(d => d.ImplementationType?.Name.EndsWith("Monitor") == true).ToList()) s.Remove(monitor); // tests poll by hand
                s.AddSingleton<TimeProvider>(_time);
                // The test client judges cookies by the real clock.
                s.ConfigureAll<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(o => o.TimeProvider = TimeProvider.System);
                s.AddSingleton<IControllerFactory>(new FakeFactory(_device, _time));
                foreach (var source in s.Where(d => d.ServiceType.Namespace == typeof(IWeatherSource).Namespace && d.ServiceType.IsInterface).ToList()) s.Remove(source);
                foreach (var route in s.Where(d => d.ServiceType == typeof(IAlertRoute)).ToList()) s.Remove(route);
                s.AddSingleton<IAlertRoute>(_alerts);
                s.AddSingleton<IWeatherSource>(_weather);
                s.AddSingleton<IPlaceFinder>(_weather);
                s.AddSingleton<IWeatherKeyChecker>(_weather);
            }));
        _client = Client();
    }

    protected HttpClient Client()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "test");
        return client;
    }

    protected async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, HttpClient? client = null) =>
        await (client ?? _client).SendAsync(new HttpRequestMessage(method, "/api" + path) { Content = JsonContent.Create(body ?? new { }) }, Ct);

    protected async Task Ok(HttpMethod method, string path, object? body = null)
    {
        var response = await Send(method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    protected async Task<JsonElement> Get(string path) => await _client.GetFromJsonAsync<JsonElement>("/api" + path, Ct);

    protected async Task SetUp()
    {
        await Ok(HttpMethod.Post, "/setup/user", new { email = "ann@example.com", name = "Ann", password = Password });
        await Ok(HttpMethod.Put, "/controller", new { address = "caddy" });
    }

    protected static object Run(int zone, int minutes) => new { zones = new[] { new { zone, minutes } } };

    protected WateringService Watering => _app.Services.GetRequiredService<WateringService>();

    /// <summary>Lets time pass as the monitor would see it.</summary>
    protected async Task Pass(TimeSpan time)
    {
        for (var end = _time.GetUtcNow() + time; _time.GetUtcNow() < end;)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Watering.PollAsync(Ct);
        }
    }

    protected int? ActiveZone => Watering.Current.Status?.Active?.Zone;

    public void Dispose()
    {
        _app.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
