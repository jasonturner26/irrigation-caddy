using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IrrigationCaddy.Api;

public enum KeyPower { Read, Water, Change }

public sealed record NewKey(string? Name, bool MayWater, bool MayChange);
public sealed record KeyView(Guid Id, string Name, bool MayWater, bool MayChange, DateTime CreatedAtUtc, DateTime? LastUsedAtUtc);

public sealed class KeyService(AppDbContext db, TimeProvider time)
{
    private const string Prefix = "irrigation_";

    /// <summary>Returns the key, which can't be read again later.</summary>
    public async Task<string> CreateAsync(Guid userId, NewKey edit)
    {
        var name = edit.Name?.Trim() ?? "";
        if (name.Length is < 1 or > AccessKey.MaxNameLength) throw new InvalidInputException($"Give the key a name of up to {AccessKey.MaxNameLength} characters.");
        if (await db.AccessKeys.CountAsync(k => k.UserId == userId) >= 50) throw new InvalidInputException("Remove a key that you no longer use first.");
        var key = Prefix + RandomNumberGenerator.GetHexString(48, lowercase: true);
        db.AccessKeys.Add(new AccessKey { UserId = userId, Name = name, Hash = Hash(key), MayWater = edit.MayWater, MayChange = edit.MayChange, CreatedAtUtc = time.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync();
        return key;
    }

    public Task<List<KeyView>> ListAsync(Guid userId) => db.AccessKeys.Where(k => k.UserId == userId).OrderBy(k => k.CreatedAtUtc)
        .Select(k => new KeyView(k.Id, k.Name, k.MayWater, k.MayChange, k.CreatedAtUtc, k.LastUsedAtUtc)).ToListAsync();

    public Task DeleteAsync(Guid id, Guid userId) => db.AccessKeys.Where(k => k.Id == id && k.UserId == userId).ExecuteDeleteAsync();

    public async Task<(AccessKey Key, User User)?> FindAsync(string key)
    {
        var hash = Hash(key);
        if (await db.AccessKeys.SingleOrDefaultAsync(k => k.Hash == hash) is not { } found) return null;
        var now = time.GetUtcNow().UtcDateTime;
        if (!(now - found.LastUsedAtUtc < TimeSpan.FromMinutes(5)))
            await db.AccessKeys.Where(k => k.Id == found.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAtUtc, now));
        return (found, await db.Users.SingleAsync(u => u.Id == found.UserId));
    }

    /// <summary>A plain hash will do, since nobody can guess 192 random bits.</summary>
    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}

/// <summary>Lets a request in with "Authorization: Bearer" and an access key.</summary>
public sealed class KeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory log, UrlEncoder encoder, KeyService keys)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, log, encoder)
{
    public new const string Scheme = "Key";
    public const string CookieOrKey = "CookieOrKey";
    /// <summary>For what only keys may use.</summary>
    public const string Policy = "NeedsKey";
    private const string PowerClaim = "power";

    public static string? FindKey(HttpRequest request) =>
        request.Headers.Authorization.ToString() is var header && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;

    public static bool Has(ClaimsPrincipal user, KeyPower power) => user.HasClaim(PowerClaim, power.ToString());

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (FindKey(Request) is not { } text) return AuthenticateResult.NoResult();
        if (await keys.FindAsync(text) is not var (key, user)) return AuthenticateResult.Fail("Unknown key");
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, $"{user.Name} ({key.Name})"),
            new Claim(PowerClaim, nameof(KeyPower.Read)),
        ], Scheme);
        if (key.MayWater) identity.AddClaim(new Claim(PowerClaim, nameof(KeyPower.Water)));
        if (key.MayChange) identity.AddClaim(new Claim(PowerClaim, nameof(KeyPower.Change)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme));
    }

    /// <summary>Tells assistants where to ask for a key.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{McpAddress.Site(Request)}{AppSignIn.ResourcePath}\"";
        return Task.CompletedTask;
    }
}

public static class AccessEndpoints
{
    private sealed record Needs(KeyPower Power);

    /// <summary>Opens an address to access keys. All others are closed to them, such as accounts and secrets.</summary>
    public static TBuilder ForKeys<TBuilder>(this TBuilder endpoint, KeyPower power) where TBuilder : IEndpointConventionBuilder => endpoint.WithMetadata(new Needs(power));

    public static AuthorizationBuilder AddKeyPolicies(this AuthorizationBuilder policies)
    {
        foreach (var power in Enum.GetValues<KeyPower>()) policies.AddPolicy(power.ToString(), p => p.RequireAssertion(c => KeyHandler.Has(c.User, power)));
        return policies.AddPolicy(KeyHandler.Policy, p => p.AddAuthenticationSchemes(KeyHandler.Scheme).RequireAuthenticatedUser());
    }

    public static void UseKeyLimits(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.User.Identity?.AuthenticationType == KeyHandler.Scheme && !context.Request.Path.StartsWithSegments(McpAddress.Path))
        {
            var needs = context.GetEndpoint()?.Metadata.GetMetadata<Needs>();
            if (needs is null || !KeyHandler.Has(context.User, needs.Power))
            {
                await Results.Problem("This access key isn't allowed to do that.", statusCode: 403).ExecuteAsync(context);
                return;
            }
        }
        await next(context);
    });

    public static void MapAccess(this RouteGroupBuilder api)
    {
        api.MapGet("/keys", async (KeyService keys, AccountService accounts, HttpContext context) => await keys.ListAsync((await accounts.FindAsync(context.User))!.Id));
        api.MapPost("/keys", async (NewKey edit, KeyService keys, AccountService accounts, HttpContext context) =>
            new { key = await keys.CreateAsync((await accounts.FindAsync(context.User))!.Id, edit) });
        api.MapDelete("/keys/{id:guid}", async (Guid id, KeyService keys, AccountService accounts, HttpContext context) =>
        {
            await keys.DeleteAsync(id, (await accounts.FindAsync(context.User))!.Id);
            return Results.NoContent();
        });
    }
}
