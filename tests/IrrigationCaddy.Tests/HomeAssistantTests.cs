using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using IrrigationCaddy.Infrastructure.Mqtt;
using Microsoft.Extensions.DependencyInjection;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>Plays Home Assistant, with a real broker on this computer.</summary>
public sealed class HomeAssistantTests : AppTests
{
    private readonly ConcurrentDictionary<string, string> _seen = new();
    private readonly ConcurrentQueue<string> _configs = new();
    private const string Config = "homeassistant/device/irrigation-caddy/config";

    private static async Task<(MqttServer Server, int Port)> Broker()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointBoundIPV6Address(IPAddress.None).WithDefaultEndpointPort(port).Build());
        server.ValidatingConnectionAsync += e =>
        {
            if (e.UserName != "garden" || e.Password != "secret") e.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            return Task.CompletedTask;
        };
        await server.StartAsync();
        return (server, port);
    }

    private async Task<IMqttClient> Listen(int port)
    {
        var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            var text = e.ApplicationMessage.ConvertPayloadToString() ?? "";
            _seen[e.ApplicationMessage.Topic] = text;
            if (e.ApplicationMessage.Topic == Config) _configs.Enqueue(text);
            return Task.CompletedTask;
        };
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).WithCredentials("garden", "secret").Build(), Ct);
        await client.SubscribeAsync("#", cancellationToken: Ct);
        return client;
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 150; i++)
        {
            if (condition()) return;
            await Task.Delay(100, Ct);
        }
        Assert.Fail("Never happened: " + what);
    }

    private bool Is(string topic, string value) => _seen.GetValueOrDefault("irrigation-caddy/" + topic) == value;

    private object Settings(int port, string password = "secret", string host = "127.0.0.1") => new { host, port, userName = "garden", password };

    [Fact]
    public async Task Shows_the_garden_and_obeys()
    {
        await SetUp();
        var (server, port) = await Broker();
        using var _ = server;
        using var home = await Listen(port);
        Task Ask(string id, string payload, bool retain = false) => home.PublishStringAsync($"irrigation-caddy/{id}/set", payload, retain: retain, cancellationToken: Ct);
        await Ok(HttpMethod.Post, "/programs", new { name = "Lawns", kind = "Minutes", days = Enum.GetNames<DayOfWeek>(), startTimes = new[] { "05:00:00" }, zones = new[] { new { zone = 2, minutes = 7 } } });
        var program = "program_" + Guid.Parse((await Get("/programs"))[0].GetProperty("id").GetString()!).ToString("N");
        await Ask("zone_3", "OPEN", retain: true); // left on the broker from long ago
        await Ok(HttpMethod.Put, "/home-assistant", Settings(port));
        using var monitor = ActivatorUtilities.CreateInstance<MqttMonitor>(_app.Services);
        await monitor.StartAsync(Ct);

        await Until(() => Is("status", "online") && Is("zone_1/state", "closed") && Is($"{program}/state", "ON"), "the first states");
        var parts = JsonDocument.Parse(_seen[Config]).RootElement.GetProperty("components");
        Assert.Equal("valve", parts.GetProperty("zone_1").GetProperty("platform").GetString());
        Assert.Equal("irrigation-caddy/zone_1/set", parts.GetProperty("zone_1").GetProperty("command_topic").GetString());
        Assert.False(parts.GetProperty("stop").TryGetProperty("state_topic", out var _));
        Assert.True((await Get("/home-assistant")).GetProperty("connected").GetBoolean());
        Assert.Null(ActiveZone);

        await Ask("zone_1", "OPEN");
        await Until(() => Is("zone_1/state", "open"), "zone 1 opens");
        Assert.Equal(1, ActiveZone);
        Assert.Equal("Home Assistant", (await Get("/history"))[0].GetProperty("startedBy").GetString());
        await Ask("zone_2", "CLOSE"); // it isn't open, so nothing happens
        await Ask("zone_1", "CLOSE");
        await Until(() => Is("zone_1/state", "closed"), "zone 1 closes");

        await Ask(program + "_run", "PRESS");
        await Until(() => Is("zone_2/state", "open"), "the program runs");
        await Ask("stop", "PRESS");
        await Until(() => Is("zone_2/state", "closed"), "it stops");
        await Ask(program, "OFF");
        await Until(() => Is($"{program}/state", "OFF"), "the program is off");
        Assert.False((await Get("/programs"))[0].GetProperty("enabled").GetBoolean());

        // Deleted programs go away, also when that happens while the app isn't connected.
        await monitor.StopAsync(Ct);
        await Until(() => Is("status", "offline"), "it says goodbye");
        await Ok(HttpMethod.Delete, $"/programs/{(await Get("/programs"))[0].GetProperty("id").GetString()}");
        _time.Advance(TimeSpan.FromMinutes(1));
        _configs.Clear();
        using var second = ActivatorUtilities.CreateInstance<MqttMonitor>(_app.Services);
        await second.StartAsync(Ct);
        await Until(() => _configs.Count == 2, "it lists the program once more, bare, and then without it");
        var configs = _configs.Select(c => JsonDocument.Parse(c).RootElement.GetProperty("components")).ToList();
        Assert.Equal("""{"platform":"switch"}""", configs[0].GetProperty(program).GetRawText());
        Assert.False(configs[1].TryGetProperty(program, out var _));

        await Ok(HttpMethod.Put, "/home-assistant", new { host = "", port });
        await Until(() => _seen[Config] == "", "Home Assistant forgets the garden");
        await second.StopAsync(Ct);
    }

    [Fact]
    public async Task Says_why_it_cannot_connect()
    {
        await SetUp();
        var (server, port) = await Broker();
        using var _ = server;
        await Ok(HttpMethod.Put, "/home-assistant", Settings(port, "wrong"));
        using var monitor = ActivatorUtilities.CreateInstance<MqttMonitor>(_app.Services);
        await monitor.StartAsync(Ct);
        async Task<string?> Problem() => (await Get("/home-assistant")).GetProperty("problem").GetString();
        await Until(() => Problem().Result?.Contains("password") == true, "a refusal");
        await Ok(HttpMethod.Put, "/home-assistant", Settings(1));
        await Until(() => Problem().Result?.Contains("isn't answering") == true, "no answer");
        Assert.DoesNotContain("secret", (await Get("/home-assistant")).GetRawText());
        await monitor.StopAsync(Ct);
    }
}
