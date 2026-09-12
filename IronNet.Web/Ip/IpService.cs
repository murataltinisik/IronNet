using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Web.Ip;

/// <summary>
/// Provides access to the current request's client connection details
/// (IP address, user agent) via <see cref="IHttpContextAccessor"/>.
/// </summary>
public class IpService : IIpService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public IpService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private HttpContext Context =>
        _httpContextAccessor.HttpContext
        ?? throw new InvalidOperationException("No active HTTP context is available.");

    public string? GetIpAddress()
    {
        // Reverse proxies (Nginx, Cloudflare, load balancers) forward the
        // original client IP in this header. Without checking it first,
        // every request would appear to come from the proxy itself.
        var forwardedFor = Context.Request.Headers["X-Forwarded-For"].FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            // X-Forwarded-For can contain a comma-separated chain of IPs
            // (client, proxy1, proxy2, ...); the first entry is the original client.
            return forwardedFor.Split(',')[0].Trim();
        }

        return Context.Connection.RemoteIpAddress?.ToString();
    }

    public string? GetUserAgent()
        => Context.Request.Headers["User-Agent"].FirstOrDefault();
}