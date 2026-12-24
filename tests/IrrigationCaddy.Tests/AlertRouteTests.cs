using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using IrrigationCaddy.Application.Alerts;
using IrrigationCaddy.Domain;
using IrrigationCaddy.Infrastructure.Alerts;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>Sends real messages to small servers on this computer.</summary>
public sealed class AlertRouteTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Alert Windy = new(AlertKind.Problem, "Morning is waiting", "Wind of 45 km/h – più tardi.");

    private static User Ann(AlertChoices alerts) => new() { Email = "ann@example.com", Name = "Ann", PasswordHash = "", CreatedAtUtc = default, Alerts = alerts };

    private static (HttpListener Server, string Address) Listen()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var address = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}/";
        free.Stop();
        var server = new HttpListener { Prefixes = { address } };
        server.Start();
        return (server, address);
    }

    [Fact]
    public async Task Ntfy_gets_a_title_a_text_and_a_priority()
    {
        var (server, address) = Listen();
        using var _ = server;
        var sending = new NtfyRoute().SendAsync(Ann(new() { NtfyTopic = "garden-123" }), Windy, new() { NtfyServer = address }, Ct);
        var request = await server.GetContextAsync();
        var body = (await JsonDocument.ParseAsync(request.Request.InputStream, cancellationToken: Ct)).RootElement;
        request.Response.Close();
        await sending;
        Assert.Equal(("garden-123", Windy.Title, Windy.Text, 4), (body.GetProperty("topic").GetString(), body.GetProperty("title").GetString(), body.GetProperty("message").GetString(), body.GetProperty("priority").GetInt32()));
    }

    [Fact]
    public async Task A_webhook_gets_the_alert_as_data()
    {
        var (server, address) = Listen();
        using var _ = server;
        var sending = new WebhookRoute(TimeProvider.System).SendAsync(Ann(new() { WebAddress = address + "hook" }), Windy, new(), Ct);
        var request = await server.GetContextAsync();
        var body = (await JsonDocument.ParseAsync(request.Request.InputStream, cancellationToken: Ct)).RootElement;
        request.Response.Close();
        await sending;
        Assert.Equal(("/hook", Windy.Kind.ToString(), Windy.Title, Windy.Text), (request.Request.Url!.AbsolutePath, body.GetProperty("kind").GetString(), body.GetProperty("title").GetString(), body.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task A_refusal_becomes_a_message_fit_to_show()
    {
        var (server, address) = Listen();
        using var _ = server;
        var sending = new NtfyRoute().SendAsync(Ann(new() { NtfyTopic = "garden-123" }), Windy, new() { NtfyServer = address }, Ct);
        var request = await server.GetContextAsync();
        request.Response.StatusCode = 429;
        request.Response.Close();
        Assert.Equal("The ntfy server answered with error 429.", (await Assert.ThrowsAsync<DeliveryException>(() => sending)).Message);
    }

    [Fact]
    public async Task Push_messages_are_encrypted_and_signed()
    {
        var (server, address) = Listen();
        using var _ = server;
        var (publicKey, privateKey) = PushKeys.Create();
        var device = new PushDevice(address + "device/1", PushKeys.Create().Public, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)), "Phone");
        var sending = new PushRoute(null!).SendAsync(Ann(new() { Devices = [device] }), Windy, new() { PushPublicKey = publicKey, PushPrivateKey = privateKey }, Ct);
        var request = await server.GetContextAsync();
        Assert.StartsWith("vapid", request.Request.Headers["Authorization"], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("aes128gcm", request.Request.Headers["Content-Encoding"]);
        request.Response.StatusCode = 201;
        request.Response.Close();
        await sending;
    }

    [Fact]
    public async Task Email_reaches_the_mail_server()
    {
        var (message, delivery) = MailServer();
        await new MailRoute().SendAsync(Ann(new() { ByEmail = true }), Windy, delivery, Ct);
        var text = await message;
        Assert.Contains("To: Ann <ann@example.com>", text);
        Assert.Contains("Subject: Morning is waiting", text);
    }

    [Fact]
    public async Task A_mail_password_is_never_sent_unencrypted()
    {
        var (message, delivery) = MailServer();
        var problem = await Assert.ThrowsAsync<DeliveryException>(() => new MailRoute().SendAsync(Ann(new() { ByEmail = true }), Windy, delivery with { MailUser = "ann", MailPassword = "secret" }, Ct));
        Assert.Contains("no encryption", problem.Message);
        Assert.DoesNotContain("AUTH", await message);
    }

    /// <summary>Just enough SMTP to take one message. The task gives everything that was received.</summary>
    private static (Task<string>, DeliverySettings) MailServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var received = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            listener.Stop();
            using var reader = new StreamReader(client.GetStream());
            await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
            var all = new List<string>();
            var inMessage = false;
            await writer.WriteLineAsync("220 test");
            while (await reader.ReadLineAsync() is { } line)
            {
                all.Add(line);
                if (inMessage && line != ".") continue;
                inMessage = line == "DATA";
                await writer.WriteLineAsync(line.StartsWith("EHLO") ? "250-test\r\n250 AUTH PLAIN" : inMessage ? "354 go on" : line == "QUIT" ? "221 bye" : "250 ok");
                if (line == "QUIT") break;
            }
            return string.Join('\n', all);
        });
        return (received, new DeliverySettings { MailHost = "127.0.0.1", MailPort = ((IPEndPoint)listener.LocalEndpoint).Port, MailFrom = "garden@example.com" });
    }
}
