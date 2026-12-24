using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using IrrigationCaddy.Api;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.HomeAssistant;
using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Reports;
using IrrigationCaddy.Application.Soil;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Controllers.IrrigationCaddy;
using IrrigationCaddy.Controllers.Simulator;
using IrrigationCaddy.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

// Lets the container check itself without extra tools in the image.
if (args is ["--health-check", var healthUrl])
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try { return (await client.GetAsync(healthUrl)).IsSuccessStatusCode ? 0 : 1; }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

var dataFolder = Path.GetFullPath(builder.Configuration["DataFolder"] ?? "data");
Directory.CreateDirectory(Path.Combine(dataFolder, "keys"));

services.AddInfrastructure(Path.Combine(dataFolder, "irrigation.db"));
services.AddDataProtection().SetApplicationName("IrrigationCaddy")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataFolder, "keys")));

services.AddSingleton(TimeProvider.System);
// For developers without the hardware: "Simulator": true, or the environment variable Simulator=true.
if (builder.Configuration.GetValue("Simulator", false)) services.AddSingleton<IControllerFactory, SimulatorFactory>();
else services.AddSingleton<IControllerFactory, IrrigationCaddyFactory>();
services.AddSingleton<ISnapshotPublisher, HubPublisher>();
services.AddSingleton<WateringService>();
services.AddHostedService<ControllerMonitor>();
services.AddSingleton<WeatherService>();
services.AddHostedService<WeatherMonitor>();
services.AddSingleton<AlertService>().AddSingleton<IAlertQueue>(s => s.GetRequiredService<AlertService>());
services.AddHostedService(s => s.GetRequiredService<AlertService>());
services.AddSingleton<ProgramService>();
services.AddHostedService<ProgramMonitor>();
services.AddHostedService<CheckInMonitor>();
services.AddSingleton<HomeAssistantLink>().AddSingleton<GardenDevice>();
services.AddScoped<ReportService>();
services.AddScoped<SoilService>();
services.AddSingleton<MonthlySummary>();
services.AddHostedService<SummaryMonitor>();
services.AddScoped<AccountService>();
services.AddScoped<GardenEditor>();
services.AddScoped<KeyService>();
services.AddSingleton<AppSignIn>();
services.AddGardenTools();

services.AddAuthentication(KeyHandler.CookieOrKey)
    .AddPolicyScheme(KeyHandler.CookieOrKey, null, o => o.ForwardDefaultSelector = context => KeyHandler.FindKey(context.Request) is null ? CookieAuthenticationDefaults.AuthenticationScheme : KeyHandler.Scheme)
    .AddScheme<AuthenticationSchemeOptions, KeyHandler>(KeyHandler.Scheme, null)
    .AddCookie(o =>
{
    o.Cookie.Name = "irrigation";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // most home setups have no HTTPS
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
    o.SlidingExpiration = true;
    o.Events.OnValidatePrincipal = AccountService.ValidateAsync;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});
// Everything needs a signed-in user unless it says otherwise.
services.AddAuthorizationBuilder().AddKeyPolicies().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(Endpoints.SignInLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // Some stations report every few seconds.
    o.AddPolicy(Endpoints.StationLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddProblemDetails();
services.AddExceptionHandler<FriendlyErrors>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

app.UseExceptionHandler();
app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "same-origin";
    // The two outside services are for the rain radar, which each user may add to the dashboard.
    headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https://tile.openstreetmap.org https://tilecache.rainviewer.com; "
        + "connect-src 'self' ws: wss: https://api.rainviewer.com; frame-ancestors 'none'";
    return next(context);
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseKeyLimits();
// A form on another website can't add this header, so it can't send commands with the user's cookie.
app.Use(async (context, next) =>
{
    // Keys aren't sent by a browser on its own, so they need no such proof.
    var changesSomething = context.User.Identity?.AuthenticationType != KeyHandler.Scheme && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method);
    if (changesSomething && context.Request.Path.StartsWithSegments("/api") && !context.Request.Headers.ContainsKey("X-Requested-With"))
    {
        await Results.Problem("The X-Requested-With header is missing.", statusCode: 400).ExecuteAsync(context);
        return;
    }
    await next(context);
});

app.MapApi();
app.MapAppSignIn();
app.MapOwnStation();
app.MapMcp(McpAddress.Path).RequireAuthorization(KeyHandler.Policy);
app.MapHub<LiveHub>("/live");
app.MapFallbackToFile("index.html").AllowAnonymous();

await app.RunAsync();
return 0;

public partial class Program;
