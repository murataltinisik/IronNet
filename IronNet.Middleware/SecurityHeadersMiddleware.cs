using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Adds common security-related HTTP response headers to every response,
/// providing baseline protection against clickjacking, MIME-sniffing,
/// and cross-site scripting without requiring per-application configuration.
/// </summary>
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        // Prevents the browser from guessing (MIME-sniffing) a different
        // content type than the one declared, which can be exploited to
        // execute disguised scripts.
        headers.Append("X-Content-Type-Options", "nosniff");

        // Prevents the page from being embedded in an <iframe> on another
        // site, protecting against clickjacking attacks.
        headers.Append("X-Frame-Options", "DENY");

        // Legacy XSS filter header for older browsers. Modern browsers
        // rely on Content-Security-Policy instead, but this remains a
        // harmless, defense-in-depth addition.
        headers.Append("X-XSS-Protection", "1; mode=block");

        // Controls how much referrer information is sent when navigating
        // away from this site — avoids leaking full URLs (which may
        // contain sensitive query parameters) to third-party sites.
        headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");

        // Restricts which browser features (camera, microphone, geolocation,
        // etc.) the page is allowed to use, disabled by default here.
        headers.Append("Permissions-Policy", "camera=(), microphone=(), geolocation=()");

        await _next(context);
    }
}