using IronNet.Middleware.Common;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Middleware;

/// <summary>
/// Adds browser security headers to every response: nosniff, frame denial,
/// referrer and permissions policies, HSTS on HTTPS and an optional CSP.
/// X-XSS-Protection is sent as "0": the old browser XSS auditor it controlled
/// is gone from modern browsers and could itself be abused; CSP replaces it.
/// </summary>
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SecurityHeadersOptions _options;
    private readonly ForwardedHeadersTrust _trust;

    public SecurityHeadersMiddleware(RequestDelegate next)
        : this(next, Options.Create(new SecurityHeadersOptions()), Options.Create(new ForwardedHeadersTrust())) { }

    public SecurityHeadersMiddleware(RequestDelegate next, IOptions<SecurityHeadersOptions> options, IOptions<ForwardedHeadersTrust> trust)
    {
        _next = next;
        _options = options.Value;
        _trust = trust.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["X-XSS-Protection"] = "0";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";

        if (_options.HstsMaxAgeDays > 0 && IsHttps(context))
        {
            long seconds = (long)TimeSpan.FromDays(_options.HstsMaxAgeDays).TotalSeconds;
            headers["Strict-Transport-Security"] = _options.HstsIncludeSubDomains
                ? $"max-age={seconds}; includeSubDomains"
                : $"max-age={seconds}";
        }

        if (!string.IsNullOrWhiteSpace(_options.ContentSecurityPolicy)
            && !_options.ContentSecurityPolicyExemptPaths.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            headers["Content-Security-Policy"] = _options.ContentSecurityPolicy;
        }

        await _next(context);
    }

    private bool IsHttps(HttpContext context)
        => context.Request.IsHttps
           || (context.Request.Headers["X-Forwarded-Proto"].ToString().StartsWith("https", StringComparison.OrdinalIgnoreCase)
               && _trust.IsTrusted(context.Connection.RemoteIpAddress));
}
