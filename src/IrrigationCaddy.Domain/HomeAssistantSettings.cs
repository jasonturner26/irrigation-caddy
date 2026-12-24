namespace IrrigationCaddy.Domain;

/// <summary>The MQTT broker through which Home Assistant sees the garden. Off without a host.</summary>
public sealed record HomeAssistantSettings
{
    public const string UsualTopic = "irrigation-caddy";
    public const string UsualPrefix = "homeassistant";

    public string? Host { get; init; }
    public int Port { get; init; } = 1883;
    public bool Tls { get; init; }
    public string? UserName { get; init; }
    public string? Password { get; init; }
    /// <summary>The start of every topic, and the device's id. Two gardens on one broker need different ones.</summary>
    public string Topic { get; init; } = UsualTopic;
    /// <summary>Where Home Assistant looks for new devices.</summary>
    public string DiscoveryPrefix { get; init; } = UsualPrefix;
}
