using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Programs;

/// <summary>Works out how long zones run, and in which parts.</summary>
public static class RunPlan
{
    /// <summary>
    /// Minutes for a weekly target. The week's rain and watering so far count towards it. A run makes up for
    /// earlier ones that were missed, but gives at most twice its usual share at once.
    /// </summary>
    /// <param name="wateredMm">Watered in the days before that still count towards this week.</param>
    public static int WeeklyMinutes(ProgramZone wanted, Zone zone, double startsPerWeek, double rainMm, double wateredMm, int maxMinutes)
    {
        var share = wanted.WeeklyMillimetres / startsPerWeek;
        var missing = wanted.WeeklyMillimetres - wateredMm - (zone.Covered ? 0 : rainMm);
        var minutes = (int)Math.Round(Math.Min(missing, 2 * share) / zone.RateOrTypical * 60, MidpointRounding.AwayFromZero);
        return missing < share * 0.1 ? 0 : Math.Clamp(minutes, 1, maxMinutes);
    }

    /// <summary>
    /// Splits long runs into parts and takes turns between zones, so that water sinks in while the others run.
    /// Rests are added only where the other zones don't take long enough.
    /// </summary>
    /// <param name="longestPart">The longest a zone may run at once, or 0 for no limit.</param>
    public static SequenceRequest Build(IReadOnlyList<RunZone> zones, Func<int, int> longestPart, int soakMinutes, int restSeconds, RunOrigin origin)
    {
        var left = zones.Select(z => (z.Zone, Minutes: Math.Max(1, (int)Math.Round(z.MinutesLeft, MidpointRounding.AwayFromZero)))).ToList();
        var steps = new List<ZoneRun>();
        var rests = new List<int>();
        var endedAt = new Dictionary<int, int>();
        var clock = 0;
        while (left.Count > 0)
        {
            var next = new List<(int Zone, int Minutes)>();
            foreach (var (zone, minutes) in left)
            {
                var part = Part(minutes, longestPart(zone));
                var rest = steps.Count == 0 ? 0 : restSeconds;
                if (endedAt.TryGetValue(zone, out var ended)) rest = Math.Max(rest, ended + soakMinutes * 60 - clock);
                steps.Add(new ZoneRun(zone, part));
                rests.Add(rest);
                clock += rest + part * 60;
                endedAt[zone] = clock;
                if (minutes > part) next.Add((zone, minutes - part));
            }
            left = next;
        }
        return new SequenceRequest(steps, rests, origin);
    }

    /// <summary>Parts of equal length, as near as whole minutes allow, none longer than the limit.</summary>
    private static int Part(int minutes, int limit) => limit <= 0 || minutes <= limit ? minutes : (int)Math.Ceiling(minutes / Math.Ceiling(minutes / (double)limit));

    public static int Seconds(SequenceRequest request) => request.Steps.Sum(s => s.Minutes * 60) + request.Rests.Sum();

    /// <summary>What is left for each zone after a sequence ended.</summary>
    public static List<RunZone> After(IReadOnlyList<RunZone> zones, SequenceResult result)
    {
        var done = new Dictionary<int, double>();
        for (var i = 0; i < result.Request.Steps.Count; i++)
        {
            var step = result.Request.Steps[i];
            var minutes = result.End == SequenceEnd.Completed || i < result.Index ? step.Minutes : i == result.Index ? result.SecondsDone / 60.0 : 0;
            done[step.Zone] = done.GetValueOrDefault(step.Zone) + minutes;
        }
        return
        [
            // Less than half a minute isn't worth opening the valve for.
            .. zones.Select(z => done.TryGetValue(z.Zone, out var minutes) ? z with { MinutesLeft = z.MinutesLeft - minutes < 0.5 ? 0 : Math.Round(z.MinutesLeft - minutes, 1) } : z),
        ];
    }
}
