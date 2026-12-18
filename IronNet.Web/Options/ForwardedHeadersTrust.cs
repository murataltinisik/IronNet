using System.Net;
using System.Net.Sockets;

namespace IronNet.Web.Options;

/// <summary>
/// Which reverse proxies may tell us the client's real IP (X-Forwarded-For)
/// and scheme (X-Forwarded-Proto). Bound from "IronNet:Services:Proxy".
/// <para>
/// Forwarded headers are plain request headers: any client can send them.
/// They are only believed when the TCP connection itself comes from one of
/// these addresses; a client talking to Kestrel directly cannot spoof its IP
/// any more. The default trusts loopback only, which matches the usual
/// "Nginx on the same server" deployment.
/// </para>
/// <example>
/// "IronNet": { "Services": { "Proxy": {
///     "KnownProxies": [ "10.0.0.5" ],
///     "KnownNetworks": [ "172.18.0.0/16" ]   // e.g. a Docker network
/// } } }
/// </example>
/// </summary>
public class ForwardedHeadersTrust
{
    /// <summary>Single proxy addresses (IPv4 or IPv6).</summary>
    public string[] KnownProxies { get; set; } = ["127.0.0.1", "::1"];

    /// <summary>Proxy networks in CIDR form, e.g. "10.0.0.0/8".</summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>
    /// Ignore X-Forwarded-* completely and always use the TCP peer address.
    /// Set it when the API is exposed without any reverse proxy.
    /// </summary>
    public bool IgnoreForwardedHeaders { get; set; }

    /// <summary>Whether a connection from <paramref name="address"/> may set forwarded headers.</summary>
    public bool IsTrusted(IPAddress? address)
    {
        if (IgnoreForwardedHeaders || address is null) return false;

        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        foreach (string proxy in KnownProxies)
        {
            if (IPAddress.TryParse(proxy, out var known) && known.Equals(address)) return true;
        }

        foreach (string network in KnownNetworks)
        {
            if (IsInNetwork(address, network)) return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the client IP from the TCP peer and X-Forwarded-For: walks
    /// the header from right to left (each proxy appends the address it saw)
    /// and returns the first address that is not a trusted proxy. Entries a
    /// client wrote itself are on the left and are never reached while a
    /// trusted proxy sits in front.
    /// </summary>
    public string? ResolveClientIp(IPAddress? remoteAddress, string? forwardedFor)
    {
        if (remoteAddress is null) return null;
        if (remoteAddress.IsIPv4MappedToIPv6) remoteAddress = remoteAddress.MapToIPv4();

        if (!IsTrusted(remoteAddress) || string.IsNullOrWhiteSpace(forwardedFor))
            return remoteAddress.ToString();

        string[] hops = forwardedFor.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        for (int i = hops.Length - 1; i >= 0; i--)
        {
            if (!IPAddress.TryParse(StripPort(hops[i]), out var hop))
                // A malformed entry means the chain can no longer be trusted:
                // stop at the last address we know is real.
                return remoteAddress.ToString();

            if (hop.IsIPv4MappedToIPv6) hop = hop.MapToIPv4();
            if (!IsTrusted(hop)) return hop.ToString();
            remoteAddress = hop;
        }

        return remoteAddress.ToString();
    }

    private static string StripPort(string value)
    {
        // "[2001:db8::1]:443" or "203.0.113.7:51234"
        if (value.StartsWith('[') && value.Contains(']')) return value[1..value.IndexOf(']')];
        int colon = value.IndexOf(':');
        return colon > 0 && value.IndexOf(':', colon + 1) < 0 ? value[..colon] : value;
    }

    private static bool IsInNetwork(IPAddress address, string cidr)
    {
        string[] parts = cidr.Split('/');
        if (parts.Length != 2
            || !IPAddress.TryParse(parts[0], out var network)
            || !int.TryParse(parts[1], out int prefixLength)
            || network.AddressFamily != address.AddressFamily)
            return false;

        byte[] addressBytes = address.GetAddressBytes();
        byte[] networkBytes = network.GetAddressBytes();
        int maxBits = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixLength < 0 || prefixLength > maxBits) return false;

        int fullBytes = prefixLength / 8;
        for (int i = 0; i < fullBytes; i++)
            if (addressBytes[i] != networkBytes[i]) return false;

        int remainingBits = prefixLength % 8;
        if (remainingBits == 0) return true;

        int mask = 0xFF << (8 - remainingBits) & 0xFF;
        return (addressBytes[fullBytes] & mask) == (networkBytes[fullBytes] & mask);
    }
}
