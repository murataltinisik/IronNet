using System.Net;
using System.Net.Sockets;

namespace IronNet.Core.Net;

/// <summary>Tells public internet addresses from private, loopback and reserved ones.</summary>
public static class IpAddressClassifier
{
    /// <summary>
    /// False for every range that is not routable on the public internet:
    /// loopback, private (10/8, 172.16/12, 192.168/16, fc00::/7), link-local
    /// (including the 169.254.169.254 cloud metadata address), carrier-grade
    /// NAT, benchmark, multicast and reserved ranges. Used to stop
    /// server-side requests (webhooks) from reaching internal services.
    /// </summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            return !(b[0] == 10                                   // 10.0.0.0/8
                     || b[0] == 0                                 // 0.0.0.0/8
                     || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) // 100.64.0.0/10 carrier-grade NAT
                     || b[0] == 127                               // loopback
                     || (b[0] == 169 && b[1] == 254)              // link-local, cloud metadata
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) // 172.16.0.0/12
                     || (b[0] == 192 && b[1] == 0 && b[2] == 0)   // 192.0.0.0/24 IETF protocol assignments
                     || (b[0] == 192 && b[1] == 168)              // 192.168.0.0/16
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) // 198.18.0.0/15 benchmarking
                     || b[0] >= 224);                             // multicast and reserved
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal
                     || address.IsIPv6SiteLocal
                     || address.IsIPv6Multicast
                     || (b[0] & 0xFE) == 0xFC                     // fc00::/7 unique local
                     || address.Equals(IPAddress.IPv6None)
                     || address.Equals(IPAddress.IPv6Any));
        }

        return false;
    }
}
