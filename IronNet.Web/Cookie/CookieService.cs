using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Web.Cookie;

/// <summary>
/// Provides cookie read/write access backed by the current HTTP context,
/// via <see cref="IHttpContextAccessor"/>. Must be used within an active
/// HTTP request — calling any member outside a request pipeline (e.g. in
/// a background job) will throw.
/// </summary>
public class CookieService : ICookieService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CookieService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private HttpContext Context =>
        _httpContextAccessor.HttpContext
        ?? throw new InvalidOperationException("No active HTTP context is available.");

    public string? Get(string key)
    {
        return Context.Request.Cookies[key];
    }

    public void Set(string key, string value, TimeSpan? expiration = null)
    {
        var options = new CookieOptions
        {
            // HttpOnly prevents client-side JavaScript from accessing the
            // cookie, mitigating XSS-based cookie theft.
            HttpOnly = true,

            // Secure ensures the cookie is only sent over HTTPS connections.
            Secure = true,

            // Strict/Lax SameSite policy mitigates CSRF attacks by
            // restricting cross-site cookie transmission.
            SameSite = SameSiteMode.Lax
        };

        if (expiration.HasValue)
        {
            options.Expires = DateTimeOffset.UtcNow.Add(expiration.Value);
        }

        Context.Response.Cookies.Append(key, value, options);
    }

    public void Remove(string key)
    {
        Context.Response.Cookies.Delete(key);
    }

    public bool Has(string key)
    {
        return Context.Request.Cookies.ContainsKey(key);
    }
}