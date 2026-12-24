using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace IrrigationCaddy.Api;

public sealed record AppRegistration(string? client_name, List<string>? redirect_uris);
public sealed record AppApproval(string? ClientId, string? RedirectUri, string? CodeChallenge, string? State, bool MayWater, bool MayChange);

/// <summary>
/// Lets an assistant ask for an access key: it sends the user to this app, who signs in and agrees, and it gets the
/// key in return. This is the part of OAuth 2.1 that the Model Context Protocol asks for. Nothing is stored until the
/// key is made, because the app's id and the code are sealed notes that only this server can read.
/// </summary>
public sealed class AppSignIn(IDataProtectionProvider protection, TimeProvider time)
{
    public const string ResourcePath = "/.well-known/oauth-protected-resource";
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(2);

    public sealed record App(string Name, List<string> Addresses);
    public sealed record Code(Guid Id, Guid UserId, string ClientId, string Address, string Challenge, NewKey Key, DateTimeOffset Until);

    private readonly IDataProtector _apps = protection.CreateProtector("AppSignIn.App");
    private readonly IDataProtector _codes = protection.CreateProtector("AppSignIn.Code");
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _used = new();

    public string Register(App app) => _apps.Protect(JsonSerializer.Serialize(app));

    /// <summary>Finds the app, if this is one of the addresses that it registered.</summary>
    public App? Find(string? clientId, string? address) =>
        Open<App>(_apps, clientId) is { } app && address is not null && app.Addresses.Any(a => Same(a, address)) ? app : null;

    public string MakeCode(Guid userId, string clientId, string address, string challenge, NewKey key) =>
        _codes.Protect(JsonSerializer.Serialize(new Code(Guid.NewGuid(), userId, clientId, address, challenge, key, time.GetUtcNow() + CodeLife)));

    /// <summary>Works once for each code.</summary>
    public Code? UseCode(string? text, string? clientId, string? address, string? verifier)
    {
        var now = time.GetUtcNow();
        foreach (var (id, until) in _used) if (until < now) _used.TryRemove(id, out _);
        if (Open<Code>(_codes, text) is not { } code || code.Until < now || code.ClientId != clientId || code.Address != address || verifier is null) return null;
        var proof = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(proof), Encoding.ASCII.GetBytes(code.Challenge))) return null;
        return _used.TryAdd(code.Id, code.Until) ? code : null;
    }

    /// <summary>HTTPS, or a program on the user's own computer.</summary>
    public static bool IsAllowed(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
        && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback));

    /// <summary>Programs on a computer take any free port, so theirs doesn't count.</summary>
    private static bool Same(string registered, string asked) => registered == asked
        || (Uri.TryCreate(registered, UriKind.Absolute, out var a) && Uri.TryCreate(asked, UriKind.Absolute, out var b)
            && a.Scheme == "http" && b.Scheme == "http" && a.IsLoopback && a.Host == b.Host && a.PathAndQuery == b.PathAndQuery && IsAllowed(asked));

    private static T? Open<T>(IDataProtector protector, string? text) where T : class
    {
        try { return text is null ? null : JsonSerializer.Deserialize<T>(protector.Unprotect(text)); }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException) { return null; }
    }
}

public static class McpAddress
{
    public const string Path = "/mcp";

    /// <summary>This site as the outside sees it. A reverse proxy says in a header that it was reached by HTTPS.</summary>
    public static string Site(HttpRequest request) =>
        $"{(request.IsHttps || request.Headers["X-Forwarded-Proto"].ToString().StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http")}://{request.Host}{request.PathBase}";
}

public static class AppSignInEndpoints
{
    public static void MapAppSignIn(this WebApplication app)
    {
        foreach (var path in new[] { AppSignIn.ResourcePath, AppSignIn.ResourcePath + McpAddress.Path })
            app.MapGet(path, (HttpRequest request) => new
            {
                resource = McpAddress.Site(request) + McpAddress.Path,
                authorization_servers = new[] { McpAddress.Site(request) },
                bearer_methods_supported = new[] { "header" },
            }).AllowAnonymous();
        app.MapGet("/.well-known/oauth-authorization-server", (HttpRequest request) =>
        {
            var site = McpAddress.Site(request);
            return new
            {
                issuer = site,
                authorization_endpoint = site + "/connect",
                token_endpoint = site + "/oauth/token",
                registration_endpoint = site + "/oauth/register",
                response_types_supported = new[] { "code" },
                grant_types_supported = new[] { "authorization_code" },
                code_challenge_methods_supported = new[] { "S256" },
                token_endpoint_auth_methods_supported = new[] { "none" },
            };
        }).AllowAnonymous();

        app.MapPost("/oauth/register", (AppRegistration edit, AppSignIn signIn) =>
        {
            var name = string.IsNullOrWhiteSpace(edit.client_name) ? "An assistant" : edit.client_name.Trim();
            if (name.Length > 60) name = name[..60];
            if (edit.redirect_uris is not { Count: > 0 and <= 10 } addresses || addresses.Any(a => a is null || a.Length > 500 || !AppSignIn.IsAllowed(a)))
                return Results.Json(new { error = "invalid_redirect_uri" }, statusCode: 400);
            return Results.Json(new
            {
                client_id = signIn.Register(new AppSignIn.App(name, addresses)), client_name = name, redirect_uris = addresses,
                token_endpoint_auth_method = "none", grant_types = new[] { "authorization_code" }, response_types = new[] { "code" },
            }, statusCode: 201);
        }).AllowAnonymous().RequireRateLimiting(Endpoints.SignInLimit);

        app.MapPost("/oauth/token", async ([FromForm] IFormCollection form, AppSignIn signIn, KeyService keys, AccountService accounts, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (form["grant_type"] != "authorization_code") return Results.Json(new { error = "unsupported_grant_type" }, statusCode: 400);
            if (signIn.UseCode(form["code"], form["client_id"], form["redirect_uri"], form["code_verifier"]) is not { } code || !await accounts.ExistsAsync(code.UserId))
                return Results.Json(new { error = "invalid_grant" }, statusCode: 400);
            return Results.Json(new { access_token = await keys.CreateAsync(code.UserId, code.Key), token_type = "Bearer" });
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(Endpoints.SignInLimit);

        // The page that asks the user, for the web app's /connect.
        var api = app.MapGroup("/api/connect");
        api.MapGet("", (string clientId, string redirectUri, AppSignIn signIn) => signIn.Find(clientId, redirectUri) is { } found
            ? new { found.Name, Host = new Uri(redirectUri).Authority, OnThisComputer = new Uri(redirectUri).IsLoopback } : throw Unknown());
        api.MapPost("", async (AppApproval approval, AppSignIn signIn, AccountService accounts, HttpContext context) =>
        {
            var found = signIn.Find(approval.ClientId, approval.RedirectUri) ?? throw Unknown();
            if (approval.CodeChallenge is not { Length: 43 }) throw Unknown();
            var user = (await accounts.FindAsync(context.User))!;
            var code = signIn.MakeCode(user.Id, approval.ClientId!, approval.RedirectUri!, approval.CodeChallenge, new NewKey(found.Name, approval.MayWater, approval.MayChange));
            var back = new Dictionary<string, string?> { ["code"] = code };
            if (approval.State is not null) back["state"] = approval.State;
            return new { goTo = QueryHelpers.AddQueryString(approval.RedirectUri!, back) };
        });
    }

    private static InvalidInputException Unknown() => new("This request to connect isn't valid. Start again from the assistant.");
}
