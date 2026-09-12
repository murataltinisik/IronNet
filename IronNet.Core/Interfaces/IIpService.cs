namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for reading client connection details from the
/// current HTTP request, such as IP address and user agent.
/// Implementations depend on the current HTTP context, making this
/// service only usable within a web request pipeline.
/// </summary>
public interface IIpService
{
    /// <summary>
    /// Gets the IP address of the client making the current request.
    /// Accounts for reverse proxies/load balancers by checking the
    /// X-Forwarded-For header before falling back to the direct
    /// connection's remote address.
    /// </summary>
    string? GetIpAddress();

    /// <summary>
    /// Gets the User-Agent header of the current request, describing
    /// the client's browser/device.
    /// </summary>
    string? GetUserAgent();
}