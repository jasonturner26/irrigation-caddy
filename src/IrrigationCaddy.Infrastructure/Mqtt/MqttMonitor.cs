using System.Collections.Concurrent;
using System.Text.Json;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.HomeAssistant;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace IrrigationCaddy.Infrastructure.Mqtt;

/// <summary>Keeps Home Assistant up to date through an MQTT broker, and passes on what it asks.</summary>
internal sealed class MqttMonitor(IServiceScopeFactory scopes, GardenDevice garden, HomeAssistantLink link, ILogger<MqttMonitor> log) : BackgroundService
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                HomeAssistantSettings settings;
                await using (var scope = scopes.CreateAsyncScope())
                    settings = (await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(stoppingToken)).HomeAssistant;
                if (settings.Host is null) await link.WaitAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                else await ServeAsync(settings, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                link.Connected = false;
                link.Problem = e switch
                {
                    MQTTnet.Exceptions.MqttClientDisconnectedException or MQTTnet.Exceptions.MqttCommunicationException or OperationCanceledException => "The MQTT broker isn't answering.",
                    RefusedException => e.Message,
                    _ => "The connection to the MQTT broker failed.",
                };
                log.LogWarning("Home Assistant: {Problem} {Detail}", link.Problem, e.Message);
                try { await link.WaitAsync(RetryAfter, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private sealed class RefusedException(string message) : Exception(message);

    /// <summary>Stays connected until the settings change. Every way of losing the connection is an exception.</summary>
    private async Task ServeAsync(HomeAssistantSettings settings, CancellationToken ct)
    {
        var configTopic = $"{settings.DiscoveryPrefix}/device/{settings.Topic}/config";
        var statusTopic = $"{settings.Topic}/status";
        var known = new ConcurrentDictionary<string, string>(); // what Home Assistant was told about, from the time before a restart too
        var commands = new ConcurrentQueue<(string Id, string Payload)>();

        using var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            var message = e.ApplicationMessage;
            if (message.Topic == configTopic) { foreach (var (id, platform) in ReadComponents(message.ConvertPayloadToString())) known.TryAdd(id, platform); }
            // A command that the broker kept from earlier must not open a valve now.
            else if (!message.Retain && commands.Count < 50 && message.Topic.Split('/') is [.., var id, "set"]) commands.Enqueue((id, message.ConvertPayloadToString() ?? ""));
            return Task.CompletedTask;
        };

        var options = new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithTcpServer(settings.Host, settings.Port)
            .WithClientId($"irrigation-{Guid.NewGuid():N}"[..23]) // the longest that every broker takes
            .WithTimeout(TimeSpan.FromSeconds(10))
            .WithWillTopic(statusTopic).WithWillPayload("offline").WithWillRetain();
        if (settings.Tls) options.WithTlsOptions(o => o.UseTls());
        if (settings.UserName is not null) options.WithCredentials(settings.UserName, settings.Password ?? "");
        var result = await client.ConnectAsync(options.Build(), ct);
        if (result.ResultCode != MqttClientConnectResultCode.Success) throw new RefusedException(Refusal(result.ResultCode));

        await client.SubscribeAsync($"{settings.Topic}/+/set", MqttQualityOfServiceLevel.AtLeastOnce, ct);
        await client.SubscribeAsync(configTopic, MqttQualityOfServiceLevel.AtLeastOnce, ct);
        await link.WaitAsync(LookEvery, ct); // lets the broker deliver what it kept
        link.Connected = true;
        link.Problem = null;

        var sent = new Dictionary<string, string>();
        var config = "";
        Task Send(string topic, string payload) => client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithRetainFlag().WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), ct);

        do
        {
            while (commands.TryDequeue(out var command))
            {
                try { await garden.ObeyAsync(command.Id, command.Payload, CancellationToken.None); }
                catch (Exception e) when (e is WateringException or ControllerException) { log.LogWarning("Home Assistant asked for {Id} {Command}, but: {Problem}", command.Id, command.Payload, e.Message); }
            }
            var entities = await garden.LookAsync(ct);
            var next = Describe(settings, statusTopic, entities, []);
            if (next != config)
            {
                var gone = known.Where(k => entities.All(e => e.Id != k.Key)).ToList();
                // Home Assistant drops an entity when it is first listed with nothing but its platform.
                if (gone.Count > 0) await Send(configTopic, Describe(settings, statusTopic, entities, gone));
                await Send(configTopic, next);
                foreach (var (id, _) in gone)
                {
                    known.TryRemove(id, out _);
                    sent.Remove(StateTopic(settings, id));
                    await Send(StateTopic(settings, id), "");
                }
                foreach (var e in entities) known[e.Id] = e.Platform;
                if (config == "") await Send(statusTopic, "online");
                config = next;
            }
            foreach (var e in entities.Where(e => e.State is not null))
            {
                var topic = StateTopic(settings, e.Id);
                if (sent.GetValueOrDefault(topic) == e.State) continue;
                await Send(topic, e.State!);
                sent[topic] = e.State!;
            }
            if (!client.IsConnected) throw new RefusedException("The MQTT broker ended the connection.");
        }
        while (!await link.WaitAsync(LookEvery, ct));

        // The settings changed. If they changed so that this device goes away, tell Home Assistant to forget it.
        link.Connected = false;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var now = (await scope.ServiceProvider.GetRequiredService<ISettingsStore>().GetAsync(ct)).HomeAssistant;
            if ((now.Host, now.Topic, now.DiscoveryPrefix) != (settings.Host, settings.Topic, settings.DiscoveryPrefix))
            {
                await Send(configTopic, "");
                foreach (var topic in sent.Keys) await Send(topic, "");
            }
        }
        await Send(statusTopic, "offline");
        await client.DisconnectAsync(cancellationToken: ct);
    }

    private static string StateTopic(HomeAssistantSettings settings, string id) => $"{settings.Topic}/{id}/state";

    private static string Describe(HomeAssistantSettings settings, string statusTopic, IReadOnlyList<Entity> entities, IEnumerable<KeyValuePair<string, string>> gone)
    {
        var components = entities.ToDictionary(e => e.Id, e =>
        {
            var c = new Dictionary<string, object>(e.Options) { ["platform"] = e.Platform, ["unique_id"] = $"{settings.Topic}_{e.Id}", ["name"] = e.Name };
            if (e.State is not null) c["state_topic"] = StateTopic(settings, e.Id);
            if (e.TakesCommands) c["command_topic"] = $"{settings.Topic}/{e.Id}/set";
            return c;
        });
        foreach (var (id, platform) in gone) components[id] = new() { ["platform"] = platform };
        return JsonSerializer.Serialize(new
        {
            device = new { identifiers = new[] { settings.Topic }, name = "Irrigation", manufacturer = "Irrigation Caddy" },
            origin = new { name = "irrigation-caddy", support_url = "https://github.com/jasonturner26/irrigation-caddy" },
            availability_topic = statusTopic,
            components,
        });
    }

    private static IEnumerable<(string Id, string Platform)> ReadComponents(string? config)
    {
        if (string.IsNullOrEmpty(config)) return [];
        try
        {
            using var json = JsonDocument.Parse(config);
            return [.. json.RootElement.GetProperty("components").EnumerateObject().Select(c => (c.Name, c.Value.GetProperty("platform").GetString()!))];
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return []; }
    }

    private static string Refusal(MqttClientConnectResultCode code) => code is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized
        ? "The MQTT broker didn't accept the user name and password." : $"The MQTT broker refused the connection ({code}).";
}
