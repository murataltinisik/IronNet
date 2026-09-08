using IronNet.Core.Geographic;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for resolving the geographic location of an IP
/// address using an external GeoIP provider.
/// </summary>
public interface IGeoLocationService
{
    /// <summary>
    /// Resolves the geographic location for the given IP address.
    /// Returns <c>null</c> if the lookup fails or the IP cannot be resolved.
    /// </summary>
    Task<GeoLocation?> LocateAsync(string ipAddress, CancellationToken cancellationToken = default);
}