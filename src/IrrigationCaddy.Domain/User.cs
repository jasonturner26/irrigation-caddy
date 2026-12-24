namespace IrrigationCaddy.Domain;

public sealed class User
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>What the user signs in with. Accounts from before version 0.2 hold their old name here.</summary>
    public required string Email { get; set; }
    public required string Name { get; set; }
    public required string PasswordHash { get; set; }
    /// <summary>Changes with the password, which signs out the user's other sessions.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public required DateTime CreatedAtUtc { get; init; }
    /// <summary>The dashboard's widgets in order, or null for the usual ones.</summary>
    public List<string>? Dashboard { get; set; }
    public AlertChoices Alerts { get; set; } = new();
}
