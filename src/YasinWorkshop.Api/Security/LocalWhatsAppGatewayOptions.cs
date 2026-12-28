using System.Net;
using System.Net.Sockets;

namespace YasinWorkshop.Api.Security;

public enum LocalWhatsAppGatewayMode
{
    Embedded,
    External,
    Disabled
}

public sealed class LocalWhatsAppGatewayOptions
{
    public const string SectionName = "Messaging:LocalWhatsApp";

    public bool Enabled { get; set; } = true;
    public string Mode { get; set; } = nameof(LocalWhatsAppGatewayMode.Embedded);
    public string BaseUrl { get; set; } = "http://127.0.0.1:5201";
    public string GatewayDirectory { get; set; } = "../../Gateway/LocalWhatsApp";
    public string? NodeExecutable { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public string[] PrivateHostNames { get; set; } = ["whatsapp-gateway"];

    public bool ShouldStartEmbeddedProcess => ResolveMode() == LocalWhatsAppGatewayMode.Embedded;

    public bool ShouldUseMessageTransport => Enabled && ResolveMode() != LocalWhatsAppGatewayMode.Disabled;

    public LocalWhatsAppGatewayMode ResolveMode()
    {
        if (string.Equals(Mode, nameof(LocalWhatsAppGatewayMode.Disabled), StringComparison.OrdinalIgnoreCase))
        {
            return LocalWhatsAppGatewayMode.Disabled;
        }

        if (string.Equals(Mode, nameof(LocalWhatsAppGatewayMode.External), StringComparison.OrdinalIgnoreCase))
        {
            return LocalWhatsAppGatewayMode.External;
        }

        if (string.Equals(Mode, nameof(LocalWhatsAppGatewayMode.Embedded), StringComparison.OrdinalIgnoreCase))
        {
            return LocalWhatsAppGatewayMode.Embedded;
        }

        throw new InvalidOperationException(
            "Messaging:LocalWhatsApp:Mode must be Embedded, External, or Disabled.");
    }

    public Uri ResolveBaseUri()
    {
        var mode = ResolveMode();
        if (mode == LocalWhatsAppGatewayMode.Disabled)
        {
            throw new InvalidOperationException("A BaseUrl is not required when the WhatsApp gateway mode is Disabled.");
        }

        if (!Uri.TryCreate(BaseUrl?.Trim(), UriKind.Absolute, out var uri)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.AbsolutePath is not ("" or "/")
            || (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Local WhatsApp Gateway BaseUrl is invalid.");
        }

        if (mode == LocalWhatsAppGatewayMode.Embedded)
        {
            if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || !IsLoopbackHost(uri.Host)
                || uri.Port != 5201)
            {
                throw new InvalidOperationException("Embedded WhatsApp Gateway must use loopback HTTP at port 5201.");
            }
        }
        else
        {
            if (!IsPrivateExternalHost(uri.Host))
            {
                throw new InvalidOperationException("External WhatsApp Gateway BaseUrl must use a private host or private Docker network name.");
            }

            if (uri.Port != 5201)
            {
                throw new InvalidOperationException("External WhatsApp Gateway must use port 5201.");
            }
        }

        return new Uri(uri.ToString().TrimEnd('/') + '/');
    }

    public bool IsPrivateExternalHost(string host)
    {
        if (IsLoopbackHost(host))
        {
            return true;
        }

        if (IPAddress.TryParse(host, out var address)
            && (address.AddressFamily == AddressFamily.InterNetwork
                ? IsPrivateIpv4(address)
                : address.AddressFamily == AddressFamily.InterNetworkV6
                    && (IPAddress.IsLoopback(address)
                        || address.IsIPv6LinkLocal
                        || address.IsIPv6UniqueLocal)))
        {
            return true;
        }

        var normalized = host.Trim().TrimEnd('.');
        if (normalized.Length == 0)
        {
            return false;
        }

        if (PrivateHostNames.Any(name =>
                string.Equals(name?.Trim().TrimEnd('.'), normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return normalized.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    private static bool IsPrivateIpv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4
            && (bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 127));
    }
}
