using IronNet.Core.Interfaces;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Web.Ip;

/// <summary>
/// Client IP and User-Agent of the current request. The IP honours
/// X-Forwarded-For only when the connection comes from a trusted proxy
/// (see <see cref="ForwardedHeadersTrust"/>), so rate limiting, brute-force
/// protection, IP blacklists and audit logs cannot be fooled by a header.
/// </summary>
public class IpService : IIpService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ForwardedHeadersTrust _trust;

    public IpService(IHttpContextAccessor httpContextAccessor, IOptions<ForwardedHeadersTrust> trust)
    {
        _httpContextAccessor = httpContextAccessor;
        _trust = trust.Value;
    }

    /// <summary>The client IP, or null outside an HTTP request (background jobs, tests).</summary>
    public string? GetIpAddress()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context is null) return null;

        return _trust.ResolveClientIp(
            context.Connection.RemoteIpAddress,
            context.Request.Headers["X-Forwarded-For"].ToString());
    }

    public string? GetUserAgent()
        => _httpContextAccessor.HttpContext?.Request.Headers.UserAgent.FirstOrDefault();
}
