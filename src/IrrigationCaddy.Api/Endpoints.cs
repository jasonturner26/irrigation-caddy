using System.Reflection;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using Microsoft.AspNetCore.Authentication;

namespace IrrigationCaddy.Api;

public sealed record ControllerChoice(string? Address);
public sealed record StartRequest(IReadOnlyList<ZoneRun>? Zones, int RestSeconds = 0, int StartAt = 0);
public sealed record GoTo(int Index);
public sealed record Extend(int Minutes);
public sealed record NewQuickStart(string? Name, List<ZoneRun>? Zones);
public sealed record LocationEdit(double? Latitude, double? Longitude, string? Name, string? TimeZone);
public sealed record WeatherKey(string? Key);
public sealed record DashboardEdit(List<string>? Widgets);
public sealed record Switch(bool On);
public sealed record Preferences(UnitSystem Units, ClockFormat ClockFormat, string TimeZone, int MaxRunMinutes, bool KeepControllerClockCorrect);
public sealed record ZoneEdit(
    int Number, string? Name, ZoneType Type, bool InUse, int DefaultMinutes, double? LitresPerMinute, double? MillimetresPerHour,
    WindRule WindRule = WindRule.Usual, double? OwnWindLimit = null, bool Covered = false);

public static class Endpoints
{
    public const string SignInLimit = "sign-in";
    private static readonly string Version = typeof(Endpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    // Commands to the controller are given CancellationToken.None: closing the browser must not leave one half done.

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
        MapAccounts(api);
        MapSettings(api);
        MapWatering(api);
        MapWeather(api);
        MapDashboard(api);
        api.MapPrograms();
        api.MapAlerts();
        api.MapFallback(() => Results.NotFound()).AllowAnonymous();
    }

    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/session", async (HttpContext context, AccountService accounts, ISettingsStore settings, WateringService watering) =>
        {
            var user = context.User.Identity?.IsAuthenticated == true ? await accounts.FindAsync(context.User) : null;
            return new
            {
                needsFirstUser = !await accounts.AnyUserAsync(),
                user = user is null ? null : new { user.Id, user.Email, user.Name },
                needsController = user is null ? (bool?)null : (await settings.GetAsync()).ControllerAddress is null,
                simulator = user is not null && watering.IsSimulator,
                version = user is null ? null : Version,
            };
        }).AllowAnonymous();

        api.MapPost("/setup/user", async (NewUser account, AccountService accounts, HttpContext context) =>
        {
            if (await accounts.CreateFirstAsync(account) is not { } user)
                return Results.Problem("Setup is already done. Sign in instead.", statusCode: 409);
            await AccountService.SignInAsync(context, user);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(SignInLimit);

        api.MapPost("/session", async (Credentials credentials, AccountService accounts, HttpContext context) =>
        {
            if (await accounts.CheckAsync(credentials) is not { } user)
                return Results.Problem("The email or password is wrong.", statusCode: 401);
            await AccountService.SignInAsync(context, user);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(SignInLimit);

        api.MapDelete("/session", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        });

        api.MapGet("/users", (AccountService accounts) => accounts.ListAsync());
        api.MapPost("/users", async (NewUser account, AccountService accounts) =>
        {
            await accounts.CreateAsync(account);
            return Results.NoContent();
        });
        api.MapDelete("/users/{id:guid}", async (Guid id, AccountService accounts, HttpContext context) =>
        {
            await accounts.DeleteAsync(id, (await accounts.FindAsync(context.User))!.Id);
            return Results.NoContent();
        });
        api.MapPut("/profile", async (Profile profile, AccountService accounts, HttpContext context) =>
        {
            var user = (await accounts.FindAsync(context.User))!;
            await accounts.ChangeProfileAsync(user, profile);
            await AccountService.SignInAsync(context, user); // the cookie holds the name
            return Results.NoContent();
        });
        api.MapPut("/password", async (PasswordChange change, AccountService accounts, HttpContext context) =>
        {
            var user = (await accounts.FindAsync(context.User))!;
            await accounts.ChangePasswordAsync(user, change);
            await AccountService.SignInAsync(context, user);
            return Results.NoContent();
        }).RequireRateLimiting(SignInLimit);
    }

    private static void MapSettings(RouteGroupBuilder api)
    {
        api.MapGet("/settings", async (ISettingsStore settings, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            return new
            {
                s.Units, s.ClockFormat, s.TimeZone, s.MaxRunMinutes, s.WinterMode, s.KeepControllerClockCorrect, s.ControllerAddress,
                s.Latitude, s.Longitude, s.PlaceName, s.ProgramsPausedUntilUtc, hasOpenWeatherKey = !string.IsNullOrEmpty(s.OpenWeatherKey), // the key itself never leaves the server
            };
        });

        api.MapPut("/settings", async (Preferences edit, ISettingsStore settings, WateringService watering) =>
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(edit.TimeZone ?? "", out _)) throw new InvalidInputException("Choose a time zone from the list.");
            if (edit.MaxRunMinutes is < 1 or > 720) throw new InvalidInputException("The longest run must be 1 to 720 minutes.");
            await settings.UpdateAsync(s =>
            {
                s.Units = edit.Units;
                s.ClockFormat = edit.ClockFormat;
                s.TimeZone = edit.TimeZone!;
                s.MaxRunMinutes = edit.MaxRunMinutes;
                s.KeepControllerClockCorrect = edit.KeepControllerClockCorrect;
            });
            watering.CheckHealthSoon();
            return Results.NoContent();
        });

        api.MapPost("/controller/test", (ControllerChoice choice, WateringService watering, CancellationToken ct) =>
            watering.TestAsync(choice.Address ?? "", ct));

        api.MapPut("/controller", (ControllerChoice choice, WateringService watering) =>
            watering.UseControllerAsync(choice.Address?.Trim() ?? "", CancellationToken.None));

        api.MapPut("/controller/options", async (ControllerOptions options, WateringService watering) =>
        {
            await watering.SetOptionsAsync(options, CancellationToken.None);
            return Results.NoContent();
        });

        api.MapGet("/zones", (IZoneStore zones, CancellationToken ct) => zones.GetAllAsync(ct));

        api.MapPut("/zones", async (IReadOnlyList<ZoneEdit> edits, IZoneStore zones, ISettingsStore settings) =>
        {
            var max = (await settings.GetAsync()).MaxRunMinutes;
            var all = await zones.GetAllAsync();
            if (!edits.Select(e => e.Number).Order().SequenceEqual(all.Select(z => z.Number))) throw new InvalidInputException("The list of zones has changed. Reload the page.");
            foreach (var edit in edits)
            {
                var name = edit.Name?.Trim() ?? "";
                if (name.Length is < 1 or > Zone.MaxNameLength) throw new InvalidInputException($"Zone {edit.Number} needs a name of up to {Zone.MaxNameLength} characters.");
                if (edit.LitresPerMinute is <= 0 or > 1000 || edit.MillimetresPerHour is <= 0 or > 500) throw new InvalidInputException($"The water rates for {name} don't look right.");
                if (edit.WindRule == WindRule.Own && edit.OwnWindLimit is null or < 1 or > 150) throw new InvalidInputException($"Give {name} a wind limit.");
                if (edit.DefaultMinutes < 1 || edit.DefaultMinutes > max) throw new InvalidInputException($"{name} can run for 1 to {max} minutes.");
            }
            await zones.ReplaceAllAsync([.. edits.Select(e => new Zone
            {
                Number = e.Number, Name = e.Name!.Trim(), Type = e.Type, InUse = e.InUse, DefaultMinutes = e.DefaultMinutes,
                LitresPerMinute = e.LitresPerMinute, MillimetresPerHour = e.MillimetresPerHour,
                WindRule = e.WindRule, OwnWindLimit = e.WindRule == WindRule.Own ? e.OwnWindLimit : null, Covered = e.Covered,
            })]);
            return Results.NoContent();
        });
    }

    private static void MapWatering(RouteGroupBuilder api)
    {
        api.MapGet("/status", (WateringService watering) => watering.Current);

        api.MapPost("/runs", async (StartRequest request, WateringService watering, HttpContext context) =>
        {
            await watering.StartAsync(new SequenceRequest(request.Zones ?? [], request.RestSeconds, new RunOrigin(context.User.Identity!.Name), request.StartAt), CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/skip", async (WateringService watering) =>
        {
            await watering.SkipZoneAsync(CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/go", async (GoTo to, WateringService watering) =>
        {
            await watering.GoToAsync(to.Index, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/pause", async (WateringService watering) =>
        {
            await watering.PauseAsync(CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/resume", async (WateringService watering) =>
        {
            await watering.ResumeAsync(CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/extend", async (Extend by, WateringService watering) =>
        {
            await watering.ExtendAsync(by.Minutes, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapDelete("/runs/current", async (WateringService watering) =>
        {
            await watering.StopAllAsync(CancellationToken.None);
            return Results.NoContent();
        });

        api.MapPut("/controller/power", async (Switch value, WateringService watering) =>
        {
            await watering.SetEnabledAsync(value.On, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPut("/winter-mode", async (Switch value, WateringService watering) =>
        {
            await watering.SetWinterModeAsync(value.On, CancellationToken.None);
            return Results.NoContent();
        });

        api.MapGet("/history", (IRunStore runs, DateTime? before, CancellationToken ct) =>
            runs.GetRecentAsync(before?.ToUniversalTime(), 50, ct));
    }

    private static void MapWeather(RouteGroupBuilder api)
    {
        api.MapGet("/weather", async (WeatherService weather, ISettingsStore settings, TimeProvider time, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            var (report, warnings, problem) = weather.Current;
            var now = time.GetUtcNow().UtcDateTime;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone));
            return new
            {
                hasLocation = s.Latitude is not null,
                s.PlaceName,
                problem,
                warnings,
                report?.Source,
                report?.FetchedAtUtc,
                report?.Current,
                hours = report?.Hours.Where(h => h.EndUtc > now && h.StartUtc < now.AddHours(48)),
                days = report is null ? null : WeatherDay.From(report.Hours, zone).Where(d => d.Date >= today).Take(7),
            };
        });

        api.MapGet("/places", (string name, IPlaceFinder places, CancellationToken ct) =>
            name.Trim().Length < 2 ? throw new InvalidInputException("Type at least two letters.") : places.FindAsync(name.Trim(), ct));

        api.MapPut("/location", async (LocationEdit edit, ISettingsStore settings, WeatherService weather, WateringService watering) =>
        {
            if (edit is { Latitude: null } or { Longitude: null } or { Latitude: < -90 or > 90 } or { Longitude: < -180 or > 180 })
                throw new InvalidInputException("The latitude must be -90 to 90 and the longitude -180 to 180.");
            if (edit.Name?.Length > 200) throw new InvalidInputException("That place name is too long.");
            await settings.UpdateAsync(s =>
            {
                s.Latitude = edit.Latitude;
                s.Longitude = edit.Longitude;
                s.PlaceName = string.IsNullOrWhiteSpace(edit.Name) ? null : edit.Name.Trim();
                if (edit.TimeZone is { } zone && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) s.TimeZone = zone;
            });
            watering.CheckHealthSoon();
            await weather.RefreshAsync(CancellationToken.None);
            return Results.NoContent();
        });

        api.MapPut("/weather-key", async (WeatherKey edit, ISettingsStore settings, IWeatherKeyChecker checker, CancellationToken ct) =>
        {
            var key = edit.Key?.Trim();
            if (key is { Length: > 100 }) throw new InvalidInputException("That key is too long.");
            if (!string.IsNullOrEmpty(key)) await checker.CheckAsync(key, ct);
            await settings.UpdateAsync(s => s.OpenWeatherKey = string.IsNullOrEmpty(key) ? null : key, CancellationToken.None);
            return Results.NoContent();
        });
    }

    private static void MapDashboard(RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", async (AccountService accounts, HttpContext context) =>
            new { widgets = (await accounts.FindAsync(context.User))!.Dashboard });
        api.MapPut("/dashboard", async (DashboardEdit edit, AccountService accounts, HttpContext context) =>
        {
            await accounts.SetDashboardAsync((await accounts.FindAsync(context.User))!, edit.Widgets);
            return Results.NoContent();
        });

        api.MapGet("/quick-starts", (IQuickStartStore store, CancellationToken ct) => store.GetAllAsync(ct));
        api.MapPost("/quick-starts", async (NewQuickStart edit, IQuickStartStore store, ISettingsStore settings, IZoneStore zones) =>
        {
            var name = edit.Name?.Trim() ?? "";
            if (name.Length is < 1 or > 40) throw new InvalidInputException("Enter a name of up to 40 characters.");
            var max = (await settings.GetAsync()).MaxRunMinutes;
            var known = (await zones.GetAllAsync()).Select(z => z.Number).ToHashSet();
            if (edit.Zones is not { Count: > 0 and <= 50 } runs || runs.Any(r => !known.Contains(r.Zone) || r.Minutes < 1 || r.Minutes > max))
                throw new InvalidInputException("Choose at least one zone, with minutes within the longest run.");
            await store.AddAsync(new QuickStart { Name = name, Zones = runs });
            return Results.NoContent();
        });
        api.MapDelete("/quick-starts/{id:guid}", async (Guid id, IQuickStartStore store) =>
        {
            await store.RemoveAsync(id);
            return Results.NoContent();
        });

        api.MapGet("/statistics/days", async (int days, IRunStore runs, ISettingsStore settings, TimeProvider time, CancellationToken ct) =>
        {
            if (days is < 1 or > 400) throw new InvalidInputException("Choose 1 to 400 days.");
            var zone = TimeZoneInfo.FindSystemTimeZoneById((await settings.GetAsync(ct)).TimeZone);
            return await WateringStatistics.ByDayAsync(runs, zone, time.GetUtcNow().UtcDateTime, days, ct);
        });
    }
}
