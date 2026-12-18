namespace IronNet.GeoLocation;

/// <summary>Bound from "IronNet:Services:GeoLocation".</summary>
public class GeoLocationOptions
{
    /// <summary>
    /// ip-api.com Pro key. With a key, requests go to https://pro.ip-api.com
    /// (encrypted, no 45 requests/minute limit, commercial use allowed). The
    /// free endpoint is HTTP-only and licensed for non-commercial use only.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>How long a looked-up IP is kept in memory. Locations rarely change.</summary>
    public int CacheMinutes { get; set; } = 360;

    /// <summary>Request timeout; a slow lookup must not hold up a login.</summary>
    public int TimeoutSeconds { get; set; } = 3;
}
