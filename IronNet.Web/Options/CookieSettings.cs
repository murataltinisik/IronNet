using Microsoft.AspNetCore.Http;

namespace IronNet.Web.Options;

/// <summary>
/// Defaults for cookies written by ICookieService. Bound from
/// "IronNet:Services:Cookie". The defaults are the safe choice for an auth
/// cookie on the same site; change SameSite to None (with Secure) only when
/// the frontend lives on a different site and must send the cookie cross-site.
/// </summary>
public class CookieSettings
{
    /// <summary>Not readable from JavaScript (protects tokens from XSS).</summary>
    public bool HttpOnly { get; set; } = true;

    /// <summary>Sent over HTTPS only. Turn off only for plain-HTTP local development.</summary>
    public bool Secure { get; set; } = true;

    public SameSiteMode SameSite { get; set; } = SameSiteMode.Lax;

    public string Path { get; set; } = "/";

    /// <summary>Cookie domain, e.g. ".example.com" to share it with subdomains. Null = current host only.</summary>
    public string? Domain { get; set; }
}
