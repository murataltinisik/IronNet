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
    internal static bool IsPublic(IPAddress address) => IronNet.Core.Net.IpAddressClassifier.IsPublic(address);
}
