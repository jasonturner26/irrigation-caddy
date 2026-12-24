using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>Access keys, and the assistants and shortcuts that use them.</summary>
public sealed class KeyTests : AppTests
{
    private async Task<string> MakeKey(bool water = false, bool change = false)
    {
        var response = await Send(HttpMethod.Post, "/keys", new { name = "Phone", mayWater = water, mayChange = change });
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("key").GetString()!;
    }

    private HttpClient With(string key)
    {
        var client = _app.CreateClient(); // without the header that browsers need
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private Task<McpClient> Assistant(string key) => McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp") }, With(key), ownsHttpClient: true), cancellationToken: Ct);

    private static string TextOf(CallToolResult result) => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private static async Task<CallToolResult> Call(McpClient client, string tool, object? arguments = null) =>
        await client.CallToolAsync(tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments ?? new { })), cancellationToken: Ct);

    [Fact]
    public async Task A_key_does_only_what_it_may()
    {
        await SetUp();
        using var reader = With(await MakeKey());
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/status", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/runs", Run(1, 5), reader)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/rules", null, reader)).StatusCode);

        using var waterer = With(await MakeKey(water: true));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/runs", Run(1, 5), waterer)).StatusCode);
        Assert.Equal(1, ActiveZone);
        Assert.Equal("Ann (Phone)", (await Get("/history"))[0].GetProperty("startedBy").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/rules", null, waterer)).StatusCode);

        // Nothing opens accounts, secrets or keys to a key.
        using var all = With(await MakeKey(water: true, change: true));
        foreach (var path in new[] { "/users", "/alerts", "/settings", "/keys", "/dashboard" })
            Assert.Equal(HttpStatusCode.Forbidden, (await all.GetAsync("/api" + path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/keys", new { name = "More", mayWater = true }, all)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await all.PostAsync("/live/negotiate", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_removed_key_stops_working()
    {
        await SetUp();
        using var client = With(await MakeKey());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/status", Ct)).StatusCode);
        var key = (await Get("/keys"))[0];
        Assert.False(key.TryGetProperty("hash", out _));
        Assert.Equal(JsonValueKind.String, key.GetProperty("lastUsedAtUtc").ValueKind);
        await Ok(HttpMethod.Delete, $"/keys/{key.GetProperty("id").GetString()}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await With("made-up").GetAsync("/api/status", Ct)).StatusCode);
    }

    [Fact]
    public async Task Assistants_need_a_key_and_not_a_cookie()
    {
        await SetUp();
        var response = await _client.PostAsJsonAsync("/mcp", new { }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("/.well-known/oauth-protected-resource", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task An_assistant_sees_only_the_tools_that_its_key_allows()
    {
        await SetUp();
        await using var reader = await Assistant(await MakeKey());
        var names = (await reader.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();
        Assert.Contains("get_garden", names);
        Assert.DoesNotContain("start_watering", names);
        Assert.DoesNotContain("save_program", names);
        await Assert.ThrowsAnyAsync<Exception>(async () => Assert.True((await Call(reader, "stop_watering")).IsError is not true));

        await using var full = await Assistant(await MakeKey(water: true, change: true));
        names = [.. (await full.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name)];
        Assert.Contains("start_watering", names);
        Assert.Contains("save_program", names);
        Assert.Equal("set_up_watering", Assert.Single(await full.ListPromptsAsync(cancellationToken: Ct)).Name);
    }

    [Fact]
    public async Task An_assistant_can_set_up_a_garden()
    {
        await SetUp();
        await using var assistant = await Assistant(await MakeKey(water: true, change: true));
        Assert.Contains("interviewing", TextOf(await Call(assistant, "get_setup_guide")));
        foreach (var tool in new[] { "get_garden", "get_watering", "get_weather", "get_soil" }) Assert.NotEqual(true, (await Call(assistant, tool)).IsError);

        await Call(assistant, "set_zone", new { number = 2, name = "Tomatoes", type = "Drip", plant = "Vegetables", soil = "Sand" });
        var zones = await Get("/zones");
        Assert.Equal("Tomatoes", zones[1].GetProperty("name").GetString());
        Assert.Equal("Sand", zones[1].GetProperty("ground").GetProperty("soil").GetString());
        Assert.NotEqual("Tomatoes", zones[0].GetProperty("name").GetString());

        var saved = await Call(assistant, "save_program", new { program = new { name = "Beds", kind = "ByNeed", zones = new[] { new { zone = 2 } }, days = new[] { "Monday", "Friday" }, startTimes = new[] { "05:00:00" }, rehearsal = true } });
        Assert.True(saved.IsError is not true, TextOf(saved));
        var program = Assert.Single((await Get("/programs")).EnumerateArray());
        Assert.Equal(("Beds", "ByNeed", true), (program.GetProperty("name").GetString(), program.GetProperty("kind").GetString(), program.GetProperty("rehearsal").GetBoolean()));

        var wrong = await Call(assistant, "save_program", new { program = new { name = "Beds", kind = "Minutes", zones = new[] { new { zone = 2, minutes = 0 } }, days = new[] { "Monday" }, startTimes = new[] { "05:00:00" } } });
        Assert.True(wrong.IsError);
        Assert.Contains("1 to 60 minutes", TextOf(wrong));

        await Call(assistant, "start_watering", new { zones = new[] { new { zone = 2, minutes = 3 } } });
        Assert.Equal(2, ActiveZone);
        await Call(assistant, "stop_watering");
        Assert.Null(ActiveZone);
        Assert.Equal("Ann (Phone)", (await Get("/history"))[0].GetProperty("startedBy").GetString());
    }

    // ---- Getting a key by signing in

    private const string Verifier = "a-long-enough-verifier-that-only-the-assistant-knows";
    private static readonly string Challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private async Task<string> Register(string address)
    {
        var response = await Client().PostAsJsonAsync("/oauth/register", new { client_name = "Helper", redirect_uris = new[] { address } }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("client_id").GetString()!;
    }

    private Task<HttpResponseMessage> Redeem(string clientId, string code, string address, string verifier = Verifier) => Client().PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = clientId, ["redirect_uri"] = address, ["code_verifier"] = verifier,
    }), Ct);

    private async Task<string> Approve(string clientId, string address)
    {
        var response = await Send(HttpMethod.Post, "/connect", new { clientId, redirectUri = address, codeChallenge = Challenge, state = "x y", mayWater = true, mayChange = false });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var goTo = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("goTo").GetString()!;
        Assert.StartsWith(address + "?", goTo);
        var query = QueryHelpers.ParseQuery(new Uri(goTo).Query);
        Assert.Equal("x y", query["state"]);
        return query["code"]!;
    }

    [Fact]
    public async Task An_assistant_gets_a_key_when_the_user_agrees()
    {
        await SetUp();
        var site = await Client().GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server", Ct);
        Assert.Equal("http://localhost/oauth/token", site.GetProperty("token_endpoint").GetString());
        const string address = "https://helper.example/back";
        var client = await Register(address);
        var asked = await Get($"/connect?clientId={Uri.EscapeDataString(client)}&redirectUri={Uri.EscapeDataString(address)}");
        Assert.Equal(("Helper", "helper.example"), (asked.GetProperty("name").GetString(), asked.GetProperty("host").GetString()));

        var code = await Approve(client, address);
        Assert.Equal(HttpStatusCode.BadRequest, (await Redeem(client, code, address, "another-verifier")).StatusCode);
        var token = await Redeem(client, code, address);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        var key = (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!;
        await using var assistant = await Assistant(key);
        var tools = (await assistant.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();
        Assert.Contains("start_watering", tools);
        Assert.DoesNotContain("save_program", tools);
        Assert.Equal(HttpStatusCode.BadRequest, (await Redeem(client, code, address)).StatusCode); // only once
    }

    [Fact]
    public async Task A_code_soon_expires_and_goes_only_where_the_app_registered()
    {
        await SetUp();
        var client = await Register("http://localhost/back");
        var code = await Approve(client, "http://localhost:5123/back"); // any port on one's own computer
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(HttpStatusCode.BadRequest, (await Redeem(client, code, "http://localhost:5123/back")).StatusCode);

        foreach (var address in new[] { "https://evil.example/back", "http://localhost/other", "http://localhost@evil.example/back" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/connect", new { clientId = client, redirectUri = address, codeChallenge = Challenge, mayWater = true })).StatusCode);
        foreach (var address in new[] { "http://evil.example/back", "javascript:alert(1)" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Client().PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { address } }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/connect", new { clientId = client }, Client())).StatusCode);
    }

    [Fact]
    public async Task A_quick_start_runs_with_one_call()
    {
        await SetUp();
        await Ok(HttpMethod.Post, "/quick-starts", new { name = "Pots", zones = new[] { new { zone = 3, minutes = 2 } } });
        var id = (await Get("/quick-starts"))[0].GetProperty("id").GetString();
        using var phone = With(await MakeKey(water: true));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.PostAsync($"/api/quick-starts/{id}/run", null, Ct)).StatusCode);
        Assert.Equal(3, ActiveZone);
    }
}
