using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;

namespace IrrigationCaddy.Controllers.IrrigationCaddy;

public sealed class IrrigationCaddyConnector(TimeProvider time) : IControllerConnector
{
    public string Type => "irrigation-caddy";
    public string DisplayName => "Irrigation Caddy";
    public bool NeedsAddress => true;

    public IIrrigationController Connect(string? address)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false, // the controller is on the home network
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxConnectionsPerServer = 1,
        };
        var http = new HttpClient(handler)
        {
            BaseAddress = ParseAddress(address),
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 256 * 1024,
        };
        http.DefaultRequestHeaders.ConnectionClose = true; // a small device with few connections to spare
        return new IrrigationCaddyController(http, time);
    }

    /// <summary>Accepts what people type, such as "192.168.1.50".</summary>
    internal static Uri ParseAddress(string? address)
    {
        var text = address?.Trim() ?? "";
        if (!text.Contains("://")) text = "http://" + text;
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0)
            return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        throw new WateringException("That address doesn't look right. Enter something like 192.168.1.50.");
    }
}
