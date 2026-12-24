using System.Text.RegularExpressions;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure.Alerts;
using Microsoft.AspNetCore.Mvc;

namespace IrrigationCaddy.Api;

public sealed record PauseEdit(DateTime? UntilUtc);
public sealed record StartOf(Guid ProgramId, DateTime PlannedAtUtc);
public sealed record AlertEdit(List<AlertKind>? Kinds, string? NtfyTopic, bool ByEmail);
public sealed record DeviceEdit(string? Endpoint, string? Key, string? Auth, string? Name);
/// <param name="MailPassword">Null keeps the stored one.</param>
public sealed record DeliveryEdit(string? NtfyServer, string? MailHost, int MailPort, string? MailUser, string? MailPassword, string? MailFrom, string? CheckInAddress);

public static partial class ProgramEndpoints
{
    public static void MapPrograms(this RouteGroupBuilder api)
    {
        api.MapGet("/programs", (IProgramStore programs, CancellationToken ct) => programs.GetAllAsync(ct));
        api.MapPost("/programs", async (WateringProgram program, IProgramStore programs, IZoneStore zones, ISettingsStore settings, TimeProvider time) =>
        {
            program.Id = Guid.NewGuid();
            await SaveAsync(program, programs, zones, settings, time);
            return new { program.Id };
        });
        api.MapPut("/programs/{id:guid}", async (Guid id, WateringProgram program, IProgramStore programs, IZoneStore zones, ISettingsStore settings, TimeProvider time) =>
        {
            if ((await programs.GetAllAsync()).All(p => p.Id != id)) return Results.NotFound();
            program.Id = id;
            await SaveAsync(program, programs, zones, settings, time);
            return Results.NoContent();
        });
        api.MapDelete("/programs/{id:guid}", async (Guid id, IProgramStore programs) =>
        {
            await programs.RemoveAsync(id);
            return Results.NoContent();
        });
        api.MapPost("/programs/{id:guid}/run", async (Guid id, ProgramService programs) =>
        {
            await programs.RunNowAsync(id, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPut("/programs-pause", async (PauseEdit edit, ISettingsStore settings) =>
        {
            await settings.UpdateAsync(s => s.ProgramsPausedUntilUtc = edit.UntilUtc?.ToUniversalTime());
            return Results.NoContent();
        });

        api.MapGet("/upcoming", (ProgramService programs, CancellationToken ct) => programs.GetUpcomingAsync(7, ct));
        api.MapPost("/upcoming/skip", async (StartOf start, ProgramService programs, HttpContext context) =>
        {
            await programs.SkipAsync(start.ProgramId, start.PlannedAtUtc.ToUniversalTime(), context.User.Identity!.Name!, CancellationToken.None);
            return Results.NoContent();
        });
        api.MapPost("/upcoming/unskip", async (StartOf start, ProgramService programs) =>
        {
            await programs.UnskipAsync(start.ProgramId, start.PlannedAtUtc.ToUniversalTime(), CancellationToken.None);
            return Results.NoContent();
        });
        api.MapGet("/program-runs", (IProgramRunStore runs, TimeProvider time, DateTime? before, CancellationToken ct) =>
            runs.GetRecentAsync(before?.ToUniversalTime() ?? time.GetUtcNow().UtcDateTime.AddSeconds(1), 30, ct));

        // The programs that the controller runs by itself.
        api.MapGet("/controller/programs", async (WateringService watering, CancellationToken ct) => await watering.GetProgramsAsync(ct) ?? []);
        api.MapPost("/programs/import", async (ProgramService programs) => new { imported = await programs.ImportAsync(CancellationToken.None) });

        api.MapGet("/rules", async (ISettingsStore settings, CancellationToken ct) => (await settings.GetAsync(ct)).Rules);
        api.MapPut("/rules", async (WateringRules rules, ISettingsStore settings) =>
        {
            if (rules.Validate() is { } problem) throw new InvalidInputException(problem);
            await settings.UpdateAsync(s => s.Rules = rules);
            return Results.NoContent();
        });
    }

    private static async Task SaveAsync(WateringProgram program, IProgramStore programs, IZoneStore zones, ISettingsStore settings, TimeProvider time)
    {
        var s = await settings.GetAsync();
        program.Name = program.Name?.Trim() ?? "";
        program.Zones ??= [];
        program.Days ??= [];
        program.StartTimes ??= [];
        if (program.CountFrom == default) program.CountFrom = Schedule.Day(time.GetUtcNow().UtcDateTime, TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone));
        if (program.Validate([.. (await zones.GetAllAsync()).Select(z => z.Number)], s.MaxRunMinutes) is { } problem) throw new InvalidInputException(problem);
        if ((await programs.GetAllAsync()).Count(p => p.Id != program.Id) >= 50) throw new InvalidInputException("That is the most programs there can be.");
        await programs.SaveAsync(program);
    }

    public static void MapAlerts(this RouteGroupBuilder api)
    {
        api.MapGet("/alerts", async (AccountService accounts, ISettingsStore settings, HttpContext context, CancellationToken ct) =>
        {
            var mine = (await accounts.FindAsync(context.User))!.Alerts;
            var d = (await settings.GetAsync(ct)).Delivery;
            return new
            {
                mine.Kinds, mine.NtfyTopic, mine.ByEmail,
                devices = mine.Devices.Select(x => new { x.Name, x.Endpoint }),
                delivery = new { d.NtfyServer, d.MailHost, d.MailPort, d.MailUser, hasMailPassword = !string.IsNullOrEmpty(d.MailPassword), d.MailFrom, d.CheckInAddress, d.CanMail },
            };
        });
        api.MapPut("/alerts", async (AlertEdit edit, AccountService accounts, IUserStore users, HttpContext context) =>
        {
            var topic = string.IsNullOrWhiteSpace(edit.NtfyTopic) ? null : edit.NtfyTopic.Trim();
            if (topic is not null && !Topic().IsMatch(topic)) throw new InvalidInputException("A topic has 8 to 64 letters, digits, dashes or underscores. Make it hard to guess.");
            var user = (await accounts.FindAsync(context.User))!;
            await users.SetAlertsAsync(user.Id, user.Alerts with { Kinds = [.. (edit.Kinds ?? []).Distinct()], NtfyTopic = topic, ByEmail = edit.ByEmail });
            return Results.NoContent();
        });
        api.MapPost("/alerts/push-key", async (ISettingsStore settings) => new
        {
            key = (await settings.UpdateAsync(s =>
            {
                if (s.Delivery.PushPublicKey is not null) return;
                var (publicKey, privateKey) = PushKeys.Create();
                s.Delivery = s.Delivery with { PushPublicKey = publicKey, PushPrivateKey = privateKey };
            })).Delivery.PushPublicKey,
        });
        api.MapPost("/alerts/devices", async (DeviceEdit device, AccountService accounts, IUserStore users, HttpContext context) =>
        {
            if (!IsWebAddress(device.Endpoint, "https") || device is not { Endpoint.Length: < 2000, Key: { Length: > 0 and < 200 }, Auth: { Length: > 0 and < 100 } })
                throw new InvalidInputException("This browser gave no usable address for messages.");
            var user = (await accounts.FindAsync(context.User))!;
            var name = device.Name?.Trim() is { Length: > 0 and <= 60 } given ? given : "Browser";
            await users.SetAlertsAsync(user.Id, user.Alerts with
            {
                Devices = [.. user.Alerts.Devices.Where(d => d.Endpoint != device.Endpoint).TakeLast(9), new PushDevice(device.Endpoint!, device.Key, device.Auth, name)],
            });
            return Results.NoContent();
        });
        api.MapDelete("/alerts/devices", async ([FromBody] DeviceEdit device, AccountService accounts, IUserStore users, HttpContext context) =>
        {
            var user = (await accounts.FindAsync(context.User))!;
            await users.SetAlertsAsync(user.Id, user.Alerts with { Devices = [.. user.Alerts.Devices.Where(d => d.Endpoint != device.Endpoint)] });
            return Results.NoContent();
        });
        api.MapPut("/alerts/delivery", async (DeliveryEdit edit, ISettingsStore settings) =>
        {
            static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            var (host, from, checkIn, ntfy) = (Text(edit.MailHost), Text(edit.MailFrom), Text(edit.CheckInAddress), Text(edit.NtfyServer) ?? DeliverySettings.PublicNtfy);
            if (!IsWebAddress(ntfy, "https", "http")) throw new InvalidInputException("The ntfy server must be a web address, such as https://ntfy.sh.");
            if (checkIn is not null && !IsWebAddress(checkIn, "https", "http")) throw new InvalidInputException("The check-in address must be a web address.");
            if (host is null != from is null) throw new InvalidInputException("Email needs both a mail server and a sender address.");
            if (from is not null && !from.Contains('@')) throw new InvalidInputException("The sender must be an email address.");
            if (edit.MailPort is < 1 or > 65535) throw new InvalidInputException("The mail port must be 1 to 65535. It is usually 587 or 465.");
            await settings.UpdateAsync(s => s.Delivery = s.Delivery with
            {
                NtfyServer = ntfy, MailHost = host, MailPort = edit.MailPort, MailUser = Text(edit.MailUser), MailFrom = from, CheckInAddress = checkIn,
                // A stored password is never sent to a different server than it was meant for.
                MailPassword = edit.MailPassword is null && host == s.Delivery.MailHost ? s.Delivery.MailPassword : Text(edit.MailPassword),
            });
            return Results.NoContent();
        });
        api.MapPost("/alerts/test", async (AlertService alerts, AccountService accounts, ISettingsStore settings, HttpContext context, CancellationToken ct) =>
            await alerts.TestAsync((await accounts.FindAsync(context.User))!, (await settings.GetAsync(ct)).Delivery, ct));
    }

    private static bool IsWebAddress(string? text, params string[] schemes) => Uri.TryCreate(text, UriKind.Absolute, out var uri) && schemes.Contains(uri.Scheme);

    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$")]
    private static partial Regex Topic();
}
