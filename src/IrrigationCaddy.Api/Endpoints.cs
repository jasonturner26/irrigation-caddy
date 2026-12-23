using System.Reflection;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using Microsoft.AspNetCore.Authentication;

namespace IrrigationCaddy.Api;

public sealed record ControllerChoice(string? Type, string? Address);
public sealed record StartRequest(IReadOnlyList<ZoneRun>? Zones);
public sealed record Switch(bool On);
public sealed record Preferences(UnitSystem Units, ClockFormat ClockFormat, string TimeZone, int MaxRunMinutes, bool KeepControllerClockCorrect);
public sealed record ZoneEdit(int Number, string? Name, bool InUse, int DefaultMinutes);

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
        api.MapFallback(() => Results.NotFound()).AllowAnonymous();
    }

    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/session", async (HttpContext context, AccountService accounts, ISettingsStore settings) =>
        {
            var signedIn = context.User.Identity?.IsAuthenticated == true;
            return new
            {
                needsFirstUser = !await accounts.AnyUserAsync(),
                user = signedIn ? context.User.Identity!.Name : null,
                needsController = signedIn ? (await settings.GetAsync()).ControllerType is null : (bool?)null,
                version = signedIn ? Version : null,
            };
        }).AllowAnonymous();

        api.MapPost("/setup/user", async (Credentials credentials, AccountService accounts, HttpContext context) =>
        {
            if (await accounts.CreateFirstAsync(credentials) is not { } user)
                return Results.Problem("Setup is already done. Sign in instead.", statusCode: 409);
            await AccountService.SignInAsync(context, user);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(SignInLimit);

        api.MapPost("/session", async (Credentials credentials, AccountService accounts, HttpContext context) =>
        {
            if (await accounts.CheckAsync(credentials) is not { } user)
                return Results.Problem("The name or password is wrong.", statusCode: 401);
            await AccountService.SignInAsync(context, user);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(SignInLimit);

        api.MapDelete("/session", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        });

        api.MapGet("/users", (AccountService accounts) => accounts.ListAsync());
        api.MapPost("/users", async (Credentials credentials, AccountService accounts) =>
        {
            await accounts.CreateAsync(credentials);
            return Results.NoContent();
        });
        api.MapDelete("/users/{id:guid}", async (Guid id, AccountService accounts, HttpContext context) =>
        {
            await accounts.DeleteAsync(id, (await accounts.FindAsync(context.User))!.Id);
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
        api.MapGet("/settings", (ISettingsStore settings, CancellationToken ct) => settings.GetAsync(ct));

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
            watering.CheckClockSoon();
            return Results.NoContent();
        });

        api.MapGet("/controllers", (WateringService watering) =>
            watering.Connectors.Select(c => new { c.Type, c.DisplayName, c.NeedsAddress }));

        api.MapPost("/controller/test", (ControllerChoice choice, WateringService watering, CancellationToken ct) =>
            watering.TestAsync(choice.Type ?? "", choice.Address, ct));

        api.MapPut("/controller", (ControllerChoice choice, WateringService watering) =>
            watering.UseControllerAsync(choice.Type ?? "", choice.Address?.Trim(), CancellationToken.None));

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
                if (edit.DefaultMinutes < 1 || edit.DefaultMinutes > max) throw new InvalidInputException($"{name} can run for 1 to {max} minutes.");
            }
            await zones.ReplaceAllAsync([.. edits.Select(e => new Zone
            {
                Number = e.Number, Name = e.Name!.Trim(), InUse = e.InUse, DefaultMinutes = e.DefaultMinutes,
            })]);
            return Results.NoContent();
        });
    }

    private static void MapWatering(RouteGroupBuilder api)
    {
        api.MapGet("/status", (WateringService watering) => watering.Current);

        api.MapPost("/runs", async (StartRequest request, WateringService watering, HttpContext context) =>
        {
            await watering.StartAsync(request.Zones ?? [], context.User.Identity!.Name!, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/runs/current/skip", async (WateringService watering) =>
        {
            await watering.SkipZoneAsync(CancellationToken.None);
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

        api.MapGet("/programs", async (WateringService watering, CancellationToken ct) =>
            new { programs = await watering.GetProgramsAsync(ct) });
        api.MapPut("/programs/{number:int}", async (int number, ControllerProgram program, WateringService watering) =>
        {
            await watering.SaveProgramAsync(program with { Number = number }, CancellationToken.None);
            return Results.NoContent();
        });

        api.MapGet("/history", (IRunStore runs, DateTime? before, CancellationToken ct) =>
            runs.GetRecentAsync(before?.ToUniversalTime(), 50, ct));
    }
}
