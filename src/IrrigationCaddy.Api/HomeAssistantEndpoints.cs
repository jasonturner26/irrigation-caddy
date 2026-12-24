using System.Text.RegularExpressions;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.HomeAssistant;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Api;

/// <param name="Password">Null keeps the stored one.</param>
public sealed record HomeAssistantEdit(string? Host, int Port, bool Tls, string? UserName, string? Password, string? Topic, string? DiscoveryPrefix);

public static partial class HomeAssistantEndpoints
{
    public static void MapHomeAssistant(this RouteGroupBuilder api)
    {
        api.MapGet("/home-assistant", async (ISettingsStore settings, HomeAssistantLink link, CancellationToken ct) =>
        {
            var h = (await settings.GetAsync(ct)).HomeAssistant;
            return new { h.Host, h.Port, h.Tls, h.UserName, hasPassword = !string.IsNullOrEmpty(h.Password), h.Topic, h.DiscoveryPrefix, link.Connected, link.Problem };
        });
        api.MapPut("/home-assistant", async (HomeAssistantEdit edit, ISettingsStore settings, HomeAssistantLink link) =>
        {
            static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            var (host, topic, prefix) = (Text(edit.Host), Text(edit.Topic) ?? HomeAssistantSettings.UsualTopic, Text(edit.DiscoveryPrefix) ?? HomeAssistantSettings.UsualPrefix);
            if (host is not null && Uri.CheckHostName(host) == UriHostNameType.Unknown) throw new InvalidInputException("Enter the broker's name or IP address only, such as 192.168.1.10.");
            if (edit.Port is < 1 or > 65535) throw new InvalidInputException("The port must be 1 to 65535. It is usually 1883, or 8883 with encryption.");
            if (!Name().IsMatch(topic) || !Name().IsMatch(prefix)) throw new InvalidInputException("Topics can have up to 40 letters, digits, dashes and underscores.");
            await settings.UpdateAsync(s => s.HomeAssistant = new HomeAssistantSettings
            {
                Host = host, Port = edit.Port, Tls = edit.Tls, UserName = Text(edit.UserName), Topic = topic, DiscoveryPrefix = prefix,
                // A stored password is never sent to a different server than it was meant for.
                Password = edit.Password is null && host == s.HomeAssistant.Host ? s.HomeAssistant.Password : Text(edit.Password),
            });
            link.Problem = null;
            link.Change();
            return Results.NoContent();
        });
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex Name();
}
