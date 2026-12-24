namespace IrrigationCaddy.Application.HomeAssistant;

/// <summary>How the connection to the broker is doing.</summary>
public sealed class HomeAssistantLink
{
    private readonly SemaphoreSlim _changed = new(0, 1);

    public bool Connected { get; set; }
    /// <summary>In plain words, why it isn't connected.</summary>
    public string? Problem { get; set; }

    /// <summary>Tells the connection that its settings changed.</summary>
    public void Change()
    {
        try { _changed.Release(); }
        catch (SemaphoreFullException) { }
    }

    /// <summary>Waits a while, or until the settings change. Returns whether they did.</summary>
    public Task<bool> WaitAsync(TimeSpan time, CancellationToken ct) => _changed.WaitAsync(time, ct);
}
