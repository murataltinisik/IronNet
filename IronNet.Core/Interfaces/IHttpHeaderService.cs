namespace IronNet.Core.Interfaces;

/// <summary>
/// Provides access to the current HTTP request's headers, for behaviors
/// that need to read a header not otherwise exposed by a more specific
/// service (e.g. IIpService for IP-related headers).
/// </summary>
public interface IHttpHeaderService
{
    string? GetHeader(string name);
}