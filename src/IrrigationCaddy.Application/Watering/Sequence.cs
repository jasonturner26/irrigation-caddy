using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Application.Watering;

public enum SequenceState { Watering, Resting, Paused }

public enum SequenceEnd
{
    Completed,
    /// <summary>Someone stopped it in this app.</summary>
    Stopped,
    /// <summary>Its program waits for better weather.</summary>
    Held,
    /// <summary>Someone started another run in this app.</summary>
    Replaced,
    /// <summary>The controller was stopped, switched off or taken over outside this app, or its rain sensor got wet.</summary>
    Interrupted,
    /// <summary>The controller couldn't be reached, or refused to start a zone.</summary>
    Failed,
}

/// <summary>Who or what a run belongs to.</summary>
public sealed record RunOrigin(string? StartedBy, Guid? ProgramRunId = null, string? ProgramName = null);

/// <param name="Rests">Seconds to wait before each step. The first one is ignored.</param>
public sealed record SequenceRequest(IReadOnlyList<ZoneRun> Steps, IReadOnlyList<int> Rests, RunOrigin Origin, int StartAt = 0)
{
    public SequenceRequest(IReadOnlyList<ZoneRun> steps, int restSeconds, RunOrigin origin, int startAt = 0)
        : this(steps, [.. steps.Select(_ => restSeconds)], origin, startAt) { }
}

/// <param name="Index">The step that was watering or coming next when it ended.</param>
/// <param name="SecondsDone">How long that step had watered.</param>
public sealed record SequenceResult(SequenceRequest Request, SequenceEnd End, int Index, int SecondsDone);

/// <summary>
/// Zones watered one after another. The app starts each zone itself, because the controller can neither
/// rest between zones nor change their order. If the app stops, the current zone ends on time and no other starts.
/// </summary>
internal sealed class Sequence(SequenceRequest request)
{
    public SequenceRequest Request { get; } = request;
    public int Index { get; set; } = request.StartAt;
    public SequenceState State { get; set; } = SequenceState.Watering;
    /// <summary>When the zone or the rest ends. While paused, when the run is given up.</summary>
    public DateTime DueUtc { get; set; }
    /// <summary>What was left of the zone when it was paused.</summary>
    public int PausedSeconds { get; set; }
    /// <summary>How long the current zone was last started for.</summary>
    public int Minutes { get; set; }
    public int Rest => Request.Rests[Index];
    public ZoneRun Step => Request.Steps[Index];
    public bool IsLast => Index == Request.Steps.Count - 1;
}

/// <summary>The current sequence as screens see it.</summary>
/// <param name="Index">The zone being watered or, during a rest, the one coming next.</param>
public sealed record SequenceView(
    IReadOnlyList<ZoneRun> Steps, int Index, SequenceState State, int RestSeconds, int SecondsLeft, string? StartedBy, string? ProgramName);
