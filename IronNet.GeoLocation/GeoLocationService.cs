using System.Text.Json;
using IronNet.Core.Interfaces;

namespace IronNet.GeoLocation;

/// <summary>
/// Resolves the geographic location of an IP address using the free
/// ip-api.com service. Intended for development/low-volume use — the
/// free tier is rate-limited to 45 requests per minute per IP.
/// </summary>
public class GeoLocationService : IGeoLocationService
{
    private readonly HttpClient _httpClient;

    public GeoLocationService(HttpClient httpClient)
        => _httpClient = httpClient;

    public async Task<Core.Geographic.GeoLocation?> LocateAsync(string ipAddress, CancellationToken cancellationToken = default)
    {
        // Loopback/private addresses (e.g. testing on localhost) can't be
        // resolved by any GeoIP provider, so avoid making a pointless call.
        if (IsPrivateOrLoopback(ipAddress))
        {
            return null;
        }

        using var response = await _httpClient.GetAsync($"/json/{ipAddress}", cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var apiResponse = await JsonSerializer.DeserializeAsync<IpApiResponse>(stream, cancellationToken: cancellationToken);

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

    private static bool IsPrivateOrLoopback(string ipAddress)
        => ipAddress is "::1" or "127.0.0.1" || ipAddress.StartsWith("192.168.") || ipAddress.StartsWith("10.");
}