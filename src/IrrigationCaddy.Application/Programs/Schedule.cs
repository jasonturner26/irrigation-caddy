using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Programs;

/// <summary>Turns a program's days and times into moments.</summary>
public static class Schedule
{
    /// <summary>Start times after <paramref name="fromUtc"/>, up to and including <paramref name="toUtc"/>, in order.</summary>
    public static IEnumerable<DateTime> Starts(WateringProgram program, DateTime fromUtc, DateTime toUtc, TimeZoneInfo zone)
    {
        if (!program.Enabled) yield break;
        var last = Day(toUtc, zone);
        for (var day = Day(fromUtc, zone); day <= last; day = day.AddDays(1))
        {
            if (!program.RunsOn(day)) continue;
            foreach (var time in program.StartTimes.Order())
            {
                var utc = ToUtc(day, time, zone);
                if (utc > fromUtc && utc <= toUtc) yield return utc;
            }
        }
    }

    /// <summary>When a run planned for a moment stops waiting. A deadline at or before the start means the next day.</summary>
    public static DateTime GiveUpAt(WateringProgram program, DateTime plannedUtc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(plannedUtc, zone);
        var day = DateOnly.FromDateTime(local);
        return ToUtc(program.KeepTryingUntil <= TimeOnly.FromDateTime(local) ? day.AddDays(1) : day, program.KeepTryingUntil, zone);
    }

    public static DateOnly Day(DateTime utc, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));

    public static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time);
        // In spring one hour doesn't exist. A start in it moves on by an hour, so it still runs.
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
