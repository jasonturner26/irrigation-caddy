namespace IrrigationCaddy.Domain;

public sealed class User
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public required string PasswordHash { get; set; }
    /// <summary>Changes with the password, which signs out the user's other sessions.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public required DateTime CreatedAtUtc { get; init; }
}
