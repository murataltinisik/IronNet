namespace IronNet.Core.Geographic;

/// <summary>
/// Represents the geographic location resolved from an IP address.
/// </summary>
public record GeoLocation(string Country, string City, double Latitude, double Longitude);