using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Programs;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Api;

/// <summary>Checks and saves changes, whether they come from the web app or from an assistant.</summary>
public sealed class GardenEditor(ISettingsStore settings, IZoneStore zones, IProgramStore programs, WateringService watering, WeatherService weather, TimeProvider time)
{
    public async Task SavePreferencesAsync(Preferences edit)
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
    }

    public async Task SaveLocationAsync(LocationEdit edit)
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
    }

    public async Task SaveZonesAsync(IReadOnlyList<ZoneEdit> edits)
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
            if (edit.Ground?.Validate() is { } problem) throw new InvalidInputException($"{name}: {problem}");
            if (edit.DefaultMinutes < 1 || edit.DefaultMinutes > max) throw new InvalidInputException($"{name} can run for 1 to {max} minutes.");
        }
        await zones.ReplaceAllAsync([.. edits.Select(e => new Zone
        {
            Number = e.Number, Name = e.Name!.Trim(), Type = e.Type, InUse = e.InUse, DefaultMinutes = e.DefaultMinutes,
            LitresPerMinute = e.LitresPerMinute, MillimetresPerHour = e.MillimetresPerHour,
            WindRule = e.WindRule, OwnWindLimit = e.WindRule == WindRule.Own ? e.OwnWindLimit : null, Covered = e.Covered,
            // Someone may have checked the soil since this form was opened.
            Ground = (e.Ground ?? new ZoneGround()) with { Reading = all.First(z => z.Number == e.Number).Ground.Reading },
        })]);
    }

    public async Task SaveReadingAsync(int zone, double? moisture)
    {
        if (moisture is < 0 or > 1) throw new InvalidInputException("Moisture must be 0 to 1.");
        var all = await zones.GetAllAsync();
        var found = all.FirstOrDefault(z => z.Number == zone) ?? throw new InvalidInputException("There is no such zone.");
        found.Ground = found.Ground with { Reading = moisture is { } m ? new SoilReading(time.GetUtcNow().UtcDateTime, m) : null };
        await zones.ReplaceAllAsync(all);
    }

    public async Task SaveRulesAsync(WateringRules rules)
    {
        if (rules.Validate() is { } problem) throw new InvalidInputException(problem);
        await settings.UpdateAsync(s => s.Rules = rules);
    }

    /// <summary>Adds the program, or replaces the one with its id.</summary>
    public async Task SaveProgramAsync(WateringProgram program)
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
}
