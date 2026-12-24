using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Soil;

/// <param name="Moisture">0 for as dry as plants can get it, 1 for full.</param>
/// <param name="Watered">mm that reached the roots.</param>
public sealed record SoilDay(DateOnly Date, double Moisture, double Rain, double Watered);

/// <summary>
/// Keeps account of the water in each zone's soil, day by day: rain and watering go in, and what sun and wind
/// draw out goes off. It is worked out anew each time, so that corrected weather corrects the estimate too.
/// </summary>
public sealed class SoilLedger
{
    /// <summary>Long enough for the starting guess not to matter any more.</summary>
    public const int Days = 30;
    /// <summary>The rest runs off or dries before it sinks in.</summary>
    private const double RainThatCounts = 0.8;

    private readonly IReadOnlyDictionary<int, Zone> _zones;
    private readonly TimeZoneInfo _timeZone;
    private readonly DateTime _nowUtc;
    private readonly WeatherReport? _report;
    private readonly Dictionary<DateOnly, DailyWeather> _weather;
    private readonly ILookup<(int Zone, DateOnly Day), (DateTime Start, double Millimetres)> _watered;
    private readonly double? _usualLoss;
    private readonly double? _latitude;
    private readonly Dictionary<int, List<SoilDay>?> _history = [];

    public SoilLedger(AppSettings settings, TimeZoneInfo timeZone, IReadOnlyDictionary<int, Zone> zones, IReadOnlyList<DailyWeather> weather, IReadOnlyList<WateringRun> runs, WeatherReport? report, DateTime nowUtc)
    {
        (_zones, _timeZone, _report, _nowUtc, _latitude) = (zones, timeZone, report, nowUtc, settings.Latitude);
        _weather = weather.ToDictionary(w => w.Date);
        _watered = runs.Where(r => zones.ContainsKey(r.ZoneNumber)).ToLookup(r => (r.ZoneNumber, Day(r.StartedAtUtc)),
            r => (r.StartedAtUtc, ((r.EndedAtUtc ?? nowUtc) - r.StartedAtUtc).TotalHours * zones[r.ZoneNumber].RateOrTypical));
        var losses = weather.OrderByDescending(w => w.Date).Take(7).Select(Loss).OfType<double>().ToList();
        _usualLoss = losses.Count == 0 ? null : losses.Average();
    }

    public DateTime NowUtc => _nowUtc;

    /// <summary>What well-watered grass loses on a day like the last seven, in mm. Null without any weather.</summary>
    public double? UsualLoss => _usualLoss;

    private DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, _timeZone));

    private double? Loss(DailyWeather day) => day.Evapotranspiration ?? (_latitude is { } latitude ? Hargreaves(day.Low, day.High, latitude, day.Date.DayOfYear) : null);

    /// <summary>Evapotranspiration from temperatures alone, for weather sources that don't give it.</summary>
    public static double Hargreaves(double low, double high, double latitude, int dayOfYear)
    {
        var turn = 2 * Math.PI * dayOfYear / 365;
        var tilt = 0.409 * Math.Sin(turn - 1.39);
        var phi = latitude * Math.PI / 180;
        var sunset = Math.Acos(Math.Clamp(-Math.Tan(phi) * Math.Tan(tilt), -1, 1));
        var sunshine = 37.6 * (1 + 0.033 * Math.Cos(turn)) * (sunset * Math.Sin(phi) * Math.Sin(tilt) + Math.Cos(phi) * Math.Cos(tilt) * Math.Sin(sunset));
        return Math.Max(0, 0.0023 * 0.408 * sunshine * ((low + high) / 2 + 17.8) * Math.Sqrt(Math.Max(0, high - low)));
    }

    /// <summary>How much is missing after some time, in mm. Thirsty plants use less, and what doesn't fit drains away.</summary>
    public static double Step(SoilFigures soil, bool covered, double missing, double loss, double rain, double watered)
    {
        var stress = missing <= soil.Trigger ? 1 : (soil.Capacity - missing) / (soil.Capacity - soil.Trigger);
        return Math.Clamp(missing + loss * soil.Need * stress - (covered ? 0 : rain * RainThatCounts) - watered, 0, soil.Capacity);
    }

    /// <summary>The last days, today as it is now. Null if there is no weather to go by.</summary>
    public IReadOnlyList<SoilDay>? History(int number)
    {
        if (_history.TryGetValue(number, out var known)) return known;
        return _history[number] = _usualLoss is null || !_zones.TryGetValue(number, out var zone) ? null : Work(zone);
    }

    private List<SoilDay> Work(Zone zone)
    {
        var soil = SoilFigures.For(zone);
        var today = Day(_nowUtc);
        var first = today.AddDays(-Days);
        var missing = soil.Trigger / 2;
        var reading = zone.Ground.Reading is { } r && r.AtUtc <= _nowUtc && Day(r.AtUtc) >= first ? r : null;
        if (reading is not null) (first, missing) = (Day(reading.AtUtc), soil.Capacity * (1 - reading.Moisture));
        var list = new List<SoilDay>();
        for (var day = first; day <= today; day = day.AddDays(1))
        {
            var since = reading is not null && day == first ? reading.AtUtc : DateTime.MinValue;
            var (loss, rain) = day == today || since != DateTime.MinValue ? Part(day, since) : Whole(day);
            var watered = _watered[(zone.Number, day)].Where(w => w.Start >= since).Sum(w => w.Millimetres) * soil.Efficiency;
            missing = Step(soil, zone.Covered, missing, loss, rain, watered);
            list.Add(new SoilDay(day, 1 - missing / soil.Capacity, Math.Round(rain, 1), Math.Round(watered, 1)));
        }
        return list;
    }

    private (double Loss, double Rain) Whole(DateOnly day) =>
        _weather.TryGetValue(day, out var w) ? (Loss(w) ?? _usualLoss!.Value, w.Rain) : (_usualLoss!.Value, 0);

    /// <summary>The part of a day after one moment and before now. A day's stored rain may still be a forecast.</summary>
    private (double Loss, double Rain) Part(DateOnly day, DateTime since)
    {
        var start = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(4, 0)), _timeZone).AddHours(-4);
        var from = since > start ? since : start;
        var to = start.AddDays(1) < _nowUtc ? start.AddDays(1) : _nowUtc;
        return Between(from, to, past: true);
    }

    private (double Loss, double Rain) Between(DateTime from, DateTime to, bool past)
    {
        double loss = 0, rain = 0, covered = 0;
        foreach (var hour in _report?.Hours ?? [])
        {
            var share = (Math.Min(hour.EndUtc.Ticks, to.Ticks) - Math.Max(hour.StartUtc.Ticks, from.Ticks)) / (double)(hour.EndUtc - hour.StartUtc).Ticks;
            if (share <= 0) continue;
            covered += share * hour.Hours;
            loss += share * (hour.Evapotranspiration ?? _usualLoss!.Value / 24 * hour.Hours);
            if (past || hour.RainChance is null or >= 50) rain += share * hour.Rain;
        }
        return (loss + Math.Max(0, (to - from).TotalHours - covered) * _usualLoss!.Value / 24, rain);
    }

    /// <summary>mm missing now, or null if unknown.</summary>
    public double? Missing(int number) => History(number) is [.., var today] ? (1 - today.Moisture) * SoilFigures.For(_zones[number]).Capacity : null;

    /// <summary>mm missing at a later time if nothing waters.</summary>
    public double Ahead(int number, double missing, DateTime fromUtc, DateTime toUtc)
    {
        if (toUtc <= fromUtc) return missing;
        var zone = _zones[number];
        var soil = SoilFigures.For(zone);
        for (var at = fromUtc; at < toUtc; at = at.AddDays(1))
        {
            var (loss, rain) = Between(at, at.AddDays(1) < toUtc ? at.AddDays(1) : toUtc, past: false);
            missing = Step(soil, zone.Covered, missing, loss, rain, 0);
        }
        return missing;
    }

    /// <summary>What a run takes off the missing water.</summary>
    public double After(int number, double missing, double minutes) =>
        Math.Max(0, missing - minutes / 60 * _zones[number].RateOrTypical * SoilFigures.For(_zones[number]).Efficiency);

    /// <summary>
    /// Minutes that fill the soil up, or 0 if the plants can do without until the next chance to water.
    /// </summary>
    /// <param name="always">Fills it up even if it could wait.</param>
    public int Minutes(int number, double missing, DateTime atUtc, DateTime? nextUtc, double share, int maxMinutes, bool always = false)
    {
        var zone = _zones[number];
        var soil = SoilFigures.For(zone);
        if (!always && Ahead(number, missing, atUtc, nextUtc ?? atUtc.AddDays(1)) < soil.Trigger) return 0;
        return Math.Clamp((int)Math.Round(missing * share / soil.Efficiency / zone.RateOrTypical * 60), 0, maxMinutes);
    }
}

/// <summary>Gathers what a <see cref="SoilLedger"/> needs.</summary>
public sealed class SoilService(ISettingsStore settings, IZoneStore zones, IRunStore runs, IDailyWeatherStore weather, WeatherService reports, TimeProvider time)
{
    public async Task<SoilLedger> LoadAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        return new SoilLedger(s, TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone), (await zones.GetAllAsync(ct)).ToDictionary(z => z.Number),
            await weather.GetAsync(today.AddDays(-SoilLedger.Days - 1), today.AddDays(1), ct), await runs.GetSinceAsync(now.AddDays(-SoilLedger.Days - 2), ct), reports.Usable, now);
    }
}
