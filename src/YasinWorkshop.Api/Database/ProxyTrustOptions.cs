using System.Net;
using System.Net.Sockets;

namespace YasinWorkshop.Api.Database;

public sealed record TrustedProxyNetwork(IPAddress Address, int PrefixLength);

public sealed class ProxyTrustOptions
{
    public const string SectionName = "ForwardedHeaders";

    public string[] KnownProxies { get; set; } = [];
    public string[] KnownNetworks { get; set; } = [];

    public IReadOnlyList<IPAddress> ResolveKnownProxies()
    {
        var proxies = new List<IPAddress>();
        foreach (var value in KnownProxies)
        {
            var text = value?.Trim();
            if (string.IsNullOrWhiteSpace(text)
                || !IPAddress.TryParse(text, out var address)
                || !IsTrustedAddress(address))
            {
                throw new InvalidOperationException("ForwardedHeaders KnownProxies must contain private or loopback IP addresses only.");
            }

            proxies.Add(address);
        }

        return proxies;
    }

    public IReadOnlyList<TrustedProxyNetwork> ResolveKnownNetworks()
    {
        var networks = new List<TrustedProxyNetwork>();
        foreach (var value in KnownNetworks)
        {
            var text = value?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new InvalidOperationException("ForwardedHeaders KnownNetworks contains an empty network.");
            }

            var slash = text.LastIndexOf('/');
            if (slash <= 0
                || !IPAddress.TryParse(text[..slash], out var address)
                || !int.TryParse(text[(slash + 1)..], out var prefixLength)
                || !IsTrustedAddress(address)
                || prefixLength == 0
                || prefixLength > (address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128))
            {
                throw new InvalidOperationException("ForwardedHeaders KnownNetworks must contain private or loopback CIDR networks only.");
            }

            networks.Add(new TrustedProxyNetwork(address, prefixLength));
        }

        return networks;
    }

    private static bool IsTrustedAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes.Length == 4
                && (bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || bytes[0] == 127);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            && (address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal);
    }
}
