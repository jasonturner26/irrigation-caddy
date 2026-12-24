using System.Net.Mail;
using System.Security.Claims;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IrrigationCaddy.Api;

public sealed record Credentials(string? Email, string? Password);
public sealed record NewUser(string? Email, string? Name, string? Password);
public sealed record Profile(string? Email, string? Name);
public sealed record PasswordChange(string? CurrentPassword, string? NewPassword);
public sealed record UserView(Guid Id, string Email, string Name, DateTime CreatedAtUtc);

public sealed class AccountService(AppDbContext db, TimeProvider time)
{
    public const int MinPasswordLength = 10;
    private const string StampClaim = "stamp";
    private static readonly PasswordHasher<User> Hasher = new();
    /// <summary>Checked when the email is unknown, so that the answer takes as long as for a real user.</summary>
    private static readonly string DecoyHash = Hasher.HashPassword(null!, Guid.NewGuid().ToString());
    private static readonly SemaphoreSlim FirstUserLock = new(1, 1);

    public Task<bool> AnyUserAsync() => db.Users.AnyAsync();

    public Task<bool> ExistsAsync(Guid id) => db.Users.AnyAsync(u => u.Id == id);

    /// <summary>Works once: as soon as a user exists, new ones can only be added by someone signed in.</summary>
    public async Task<User?> CreateFirstAsync(NewUser account)
    {
        await FirstUserLock.WaitAsync();
        try { return await AnyUserAsync() ? null : await CreateAsync(account); }
        finally { FirstUserLock.Release(); }
    }

    public async Task<User> CreateAsync(NewUser account)
    {
        var (email, name) = await CheckProfileAsync(new Profile(account.Email, account.Name), null);
        CheckPassword(account.Password);
        var user = new User { Email = email, Name = name, PasswordHash = "", CreatedAtUtc = time.GetUtcNow().UtcDateTime };
        user.PasswordHash = Hasher.HashPassword(user, account.Password!);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task ChangeProfileAsync(User user, Profile profile)
    {
        (user.Email, user.Name) = await CheckProfileAsync(profile, user.Id);
        await db.SaveChangesAsync();
    }

    private async Task<(string Email, string Name)> CheckProfileAsync(Profile profile, Guid? self)
    {
        var email = profile.Email?.Trim() ?? "";
        var name = profile.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 40) throw new InvalidInputException("Enter a name of up to 40 characters.");
        if (email.Length > 200 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email) throw new InvalidInputException("Enter an email address, such as sam@example.com.");
        if (await db.Users.AnyAsync(u => u.Email == email && u.Id != self)) throw new InvalidInputException("Someone already signs in with that email.");
        return (email, name);
    }

    public async Task SetDashboardAsync(User user, List<string>? widgets)
    {
        if (widgets is { Count: > 50 } || widgets?.Any(w => w is null || w.Length is 0 or > 40) == true) throw new InvalidInputException("That dashboard isn't valid.");
        user.Dashboard = widgets;
        await db.SaveChangesAsync();
    }

    public async Task<User?> CheckAsync(Credentials credentials)
    {
        var email = credentials.Email?.Trim() ?? "";
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email);
        var result = Hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? DecoyHash, credentials.Password ?? "");
        return user is null || result == PasswordVerificationResult.Failed ? null : user;
    }

    public async Task ChangePasswordAsync(User user, PasswordChange change)
    {
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, change.CurrentPassword ?? "") == PasswordVerificationResult.Failed)
            throw new InvalidInputException("The current password is wrong.");
        CheckPassword(change.NewPassword);
        user.PasswordHash = Hasher.HashPassword(user, change.NewPassword!);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(Guid id, Guid self)
    {
        if (id == self) throw new InvalidInputException("You can't remove yourself.");
        await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
    }

    public Task<User?> FindAsync(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? db.Users.SingleOrDefaultAsync(u => u.Id == id) : Task.FromResult<User?>(null);

    public Task<List<UserView>> ListAsync() =>
        db.Users.OrderBy(u => u.Name).Select(u => new UserView(u.Id, u.Email, u.Name, u.CreatedAtUtc)).ToListAsync();

    public static Task SignInAsync(HttpContext context, User user) => context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(StampClaim, user.SecurityStamp),
        ], CookieAuthenticationDefaults.AuthenticationScheme)),
        new AuthenticationProperties { IsPersistent = true });

    /// <summary>Rejects the cookies of removed users and of sessions from before a password change.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
        var user = await accounts.FindAsync(context.Principal!);
        if (user is not null && user.SecurityStamp == context.Principal!.FindFirstValue(StampClaim)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private static void CheckPassword(string? password)
    {
        if (password is null || password.Length < MinPasswordLength) throw new InvalidInputException($"Use at least {MinPasswordLength} characters for the password.");
        if (password.Length > 200) throw new InvalidInputException("That password is too long.");
    }
}

public sealed class InvalidInputException(string message) : Exception(message);
