namespace IrrigationCaddy.Domain;

public enum AlertKind
{
    ProgramStarted,
    ProgramFinished,
    /// <summary>A program was skipped, or gave up waiting.</summary>
    ProgramSkipped,
    /// <summary>A program has to wait, for example for wind.</summary>
    ProgramWaiting,
    /// <summary>Lost contact, a zone that didn't start, and other faults.</summary>
    Problem,
    MonthlySummary,
}

/// <summary>A browser or installed app that agreed to receive push messages.</summary>
public sealed record PushDevice(string Endpoint, string Key, string Auth, string Name);

/// <summary>What one person wants to be told, and how.</summary>
public sealed record AlertChoices
{
    public IReadOnlyList<AlertKind> Kinds { get; init; } = [AlertKind.ProgramSkipped, AlertKind.Problem];
    /// <summary>The topic in the ntfy app. Anyone who knows it can read the alerts.</summary>
    public string? NtfyTopic { get; init; }
    public bool ByEmail { get; init; }
    /// <summary>A webhook: called with each alert as JSON, for home automation and the like.</summary>
    public string? WebAddress { get; init; }
    public IReadOnlyList<PushDevice> Devices { get; init; } = [];
}

/// <summary>How the app sends alerts. All of it is optional.</summary>
public sealed record DeliverySettings
{
    public const string PublicNtfy = "https://ntfy.sh";

    public string NtfyServer { get; init; } = PublicNtfy;
    public string? MailHost { get; init; }
    public int MailPort { get; init; } = 587;
    public string? MailUser { get; init; }
    public string? MailPassword { get; init; }
    public string? MailFrom { get; init; }
    /// <summary>Called every few minutes while all is well, so that an outside service can notice when the app is down.</summary>
    public string? CheckInAddress { get; init; }
    /// <summary>Made on first use. Identifies this app to the push services of browsers.</summary>
    public string? PushPublicKey { get; init; }
    public string? PushPrivateKey { get; init; }

    public bool CanMail => MailHost is not null && MailFrom is not null;
}
