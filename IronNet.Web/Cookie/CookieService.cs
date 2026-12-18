using IronNet.Core.Interfaces;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Web.Cookie;

public class CookieService : ICookieService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly CookieSettings _settings;

    public CookieService(IHttpContextAccessor httpContextAccessor, IOptions<CookieSettings> settings)
    {
        _httpContextAccessor = httpContextAccessor;
        _settings = settings.Value;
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
        var options = BuildOptions();

        if (expiration.HasValue)
        {
            options.Expires = DateTimeOffset.UtcNow.Add(expiration.Value);
            options.MaxAge = expiration.Value;
        }

        Context.Response.Cookies.Append(key, value, options);
    }

    public void Remove(string key)
    {
        // Path and Domain must match the ones the cookie was written with,
        // otherwise the browser keeps the original cookie.
        Context.Response.Cookies.Delete(key, BuildOptions());
    }

    public bool Has(string key)
    {
        return Context.Request.Cookies.ContainsKey(key);
    }

    private CookieOptions BuildOptions() => new()
    {
        HttpOnly = _settings.HttpOnly,
        Secure = _settings.Secure,
        SameSite = _settings.SameSite,
        Path = _settings.Path,
        Domain = _settings.Domain
    };
}
