using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace IronNet.GeoLocation;

/// <summary>
/// IP → country/city via ip-api.com. Private, loopback, link-local and other
/// non-public addresses are answered locally with null (they have no location
/// and must not leak to a third party). Results, including "unknown", are
/// cached in memory to stay well under the provider's rate limit.
/// </summary>
public class GeoLocationService : IGeoLocationService
{
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly GeoLocationOptions _options;

    public GeoLocationService(HttpClient httpClient, IMemoryCache cache, IOptions<GeoLocationOptions> options)
    {
        _httpClient = httpClient;
        _cache = cache;
        _options = options.Value;
    }

    public async Task<Core.Geographic.GeoLocation?> LocateAsync(string ipAddress, CancellationToken cancellationToken = default)
    {
        if (!IPAddress.TryParse(ipAddress, out var address) || !IsPublic(address))
        {
            return null;
        }

        string normalized = address.ToString();
        string cacheKey = $"IronNet:Geo:{normalized}";

        if (_cache.TryGetValue(cacheKey, out Core.Geographic.GeoLocation? cached))
        {
            return cached;
        }

        var location = await LookupAsync(normalized, cancellationToken);
        _cache.Set(cacheKey, location, TimeSpan.FromMinutes(_options.CacheMinutes));
        return location;
    }

    private async Task<Core.Geographic.GeoLocation?> LookupAsync(string ipAddress, CancellationToken cancellationToken)
    {
        string url = string.IsNullOrWhiteSpace(_options.ApiKey)
            ? $"http://ip-api.com/json/{ipAddress}?fields=status,country,city,lat,lon"
            : $"https://pro.ip-api.com/json/{ipAddress}?fields=status,country,city,lat,lon&key={Uri.EscapeDataString(_options.ApiKey)}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            using var response = await _httpClient.GetAsync(url, timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var apiResponse = await JsonSerializer.DeserializeAsync<IpApiResponse>(stream, cancellationToken: timeout.Token);

            if (apiResponse is null || apiResponse.Status != "success")
            {
                return null;
            }

            return new Core.Geographic.GeoLocation(
                apiResponse.Country ?? string.Empty,
                apiResponse.City ?? string.Empty,
                apiResponse.Lat,
                apiResponse.Lon);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException
                                          && !cancellationToken.IsCancellationRequested)
        {
            // Location is optional information: an outage or timeout means "unknown".
            return null;
        }
    }

    /// <summary>False for every range that is not routable on the public internet.</summary>
    internal static bool IsPublic(IPAddress address)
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
                     || (b[0] == 169 && b[1] == 254)              // link-local
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) // 172.16.0.0/12
                     || (b[0] == 192 && b[1] == 168)              // 192.168.0.0/16
                     || b[0] >= 224);                             // multicast and reserved
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal
                     || address.IsIPv6SiteLocal
                     || address.IsIPv6Multicast
                     || (b[0] & 0xFE) == 0xFC                     // fc00::/7 unique local
                     || address.Equals(IPAddress.IPv6None));
        }

        return false;
    }
}
