using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IrrigationCaddy.Application;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Domain;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace IrrigationCaddy.Infrastructure.Alerts;

internal static class Sending
{
    public static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Runs a web request and turns every failure into a <see cref="DeliveryException"/>.</summary>
    public static async Task TryAsync(string service, Func<Task<HttpResponseMessage>> send, CancellationToken ct)
    {
        try
        {
            using var response = await send();
            if (!response.IsSuccessStatusCode) throw new DeliveryException($"{service} answered with error {(int)response.StatusCode}.");
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new DeliveryException($"{service} isn't answering.", e);
        }
    }
}

/// <summary>https://ntfy.sh, or a server of one's own.</summary>
internal sealed class NtfyRoute(HttpClient? http = null) : IAlertRoute
{
    private readonly HttpClient _http = http ?? Sending.Http;

    public string Name => "ntfy";
    public bool Reaches(User user, DeliverySettings delivery) => !string.IsNullOrEmpty(user.Alerts.NtfyTopic);

    public Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default) => Sending.TryAsync("The ntfy server", () => _http.PostAsJsonAsync(delivery.NtfyServer,
        new { topic = user.Alerts.NtfyTopic, title = alert.Title, message = alert.Text, tags = new[] { alert.Kind == AlertKind.Problem ? "warning" : "potted_plant" }, priority = alert.Kind == AlertKind.Problem ? 4 : 3 }, ct), ct);
}

/// <summary>Calls an address of the user's own choice.</summary>
internal sealed class WebhookRoute(TimeProvider time, HttpClient? http = null) : IAlertRoute
{
    private readonly HttpClient _http = http ?? Sending.Http;

    public string Name => "webhook";
    public bool Reaches(User user, DeliverySettings delivery) => user.Alerts.WebAddress is not null;

    public Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default) => Sending.TryAsync("The webhook", () => _http.PostAsJsonAsync(user.Alerts.WebAddress,
        new { kind = alert.Kind.ToString(), title = alert.Title, text = alert.Text, atUtc = time.GetUtcNow().UtcDateTime }, ct), ct);
}

/// <summary>Messages to browsers and to the app on a phone's Home Screen. Browsers allow this only over HTTPS.</summary>
internal sealed class PushRoute(IServiceScopeFactory scopes) : IAlertRoute
{
    private readonly PushServiceClient _client = new(Sending.Http);

    public string Name => "push";
    public bool Reaches(User user, DeliverySettings delivery) => user.Alerts.Devices.Count > 0 && delivery.PushPublicKey is not null;

    public async Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default)
    {
        using var sender = new VapidAuthentication(delivery.PushPublicKey, delivery.PushPrivateKey) { Subject = "https://github.com/jasonturner26/irrigation-caddy" };
        var text = JsonSerializer.Serialize(new { title = alert.Title, body = alert.Text });
        var failed = false;
        foreach (var device in user.Alerts.Devices)
        {
            var target = new PushSubscription { Endpoint = device.Endpoint };
            target.SetKey(PushEncryptionKeyName.P256DH, device.Key);
            target.SetKey(PushEncryptionKeyName.Auth, device.Auth);
            try
            {
                await _client.RequestPushMessageDeliveryAsync(target, new PushMessage(text)
                {
                    TimeToLive = 6 * 60 * 60,
                    Urgency = alert.Kind == AlertKind.Problem ? PushMessageUrgency.High : PushMessageUrgency.Normal,
                }, sender, ct);
            }
            catch (PushServiceClientException e) when (e.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                await ForgetAsync(user.Id, device.Endpoint, ct); // the browser took its permission back
            }
            catch (Exception e) when (e is PushServiceClientException or HttpRequestException or FormatException or ArgumentException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                failed = true;
            }
        }
        if (failed) throw new DeliveryException("The push service of a browser didn't take the message.");
    }

    private async Task ForgetAsync(Guid userId, string endpoint, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        if ((await users.GetAllAsync(ct)).FirstOrDefault(u => u.Id == userId) is { } user)
            await users.SetAlertsAsync(userId, user.Alerts with { Devices = [.. user.Alerts.Devices.Where(d => d.Endpoint != endpoint)] }, ct);
    }
}

/// <summary>Any mail account that allows SMTP.</summary>
internal sealed class MailRoute : IAlertRoute
{
    public string Name => "email";
    public bool Reaches(User user, DeliverySettings delivery) => user.Alerts.ByEmail && delivery.CanMail && user.Email.Contains('@');

    public async Task SendAsync(User user, Alert alert, DeliverySettings delivery, CancellationToken ct = default)
    {
        if (delivery is not { MailHost: { } host, MailFrom: { } from }) return;
        using var message = new MimeMessage { Subject = alert.Title, Body = new TextPart("plain") { Text = alert.Text } };
        try
        {
            message.From.Add(new MailboxAddress("Irrigation", from));
            message.To.Add(new MailboxAddress(user.Name, user.Email));
            using var client = new SmtpClient { Timeout = 20_000 };
            await client.ConnectAsync(host, delivery.MailPort, delivery.MailPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable, ct);
            if (!string.IsNullOrEmpty(delivery.MailUser))
            {
                if (!client.IsSecure) throw new DeliveryException("The mail server offers no encryption, so the password wasn't sent.");
                await client.AuthenticateAsync(delivery.MailUser, delivery.MailPassword ?? "", ct);
            }
            await client.SendAsync(message, cancellationToken: ct);
            await client.DisconnectAsync(true, ct);
        }
        catch (AuthenticationException e) { throw new DeliveryException("The mail server refused the user name or password.", e); }
        catch (Exception e) when (e is not DeliveryException && !(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            throw new DeliveryException("The mail server didn't take the message. Check its name, port and sender address.", e);
        }
    }
}

internal sealed class CheckIn : ICheckIn
{
    public Task CallAsync(string address, CancellationToken ct = default) => Sending.TryAsync("The check-in service", () => Sending.Http.GetAsync(address, ct), ct);
}

public static class PushKeys
{
    /// <summary>A new pair of keys (P-256) in the form that browsers expect.</summary>
    public static (string Public, string Private) Create()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        static string Text(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (Text([4, .. p.Q.X!, .. p.Q.Y!]), Text(p.D!));
    }
}
