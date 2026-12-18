namespace IronNet.Middleware.Common;

/// <summary>Bound from "IronNet:Services:SecurityHeaders".</summary>
public class SecurityHeadersOptions
{
    /// <summary>
    /// Strict-Transport-Security max-age in days, sent on HTTPS responses only.
    /// Browsers then refuse plain HTTP for the site. 0 disables HSTS.
    /// </summary>
    public int HstsMaxAgeDays { get; set; } = 365;

    public bool HstsIncludeSubDomains { get; set; } = true;

    /// <summary>
    /// Content-Security-Policy. Null (default) sends none, because API docs
    /// UIs (Scalar, Swagger) served by the same app need scripts and styles.
    /// For a pure JSON API set "default-src 'none'; frame-ancestors 'none'".
    /// </summary>
    public string? ContentSecurityPolicy { get; set; }

    /// <summary>Paths that never get the CSP header (e.g. "/scalar"), compared as prefixes.</summary>
    public string[] ContentSecurityPolicyExemptPaths { get; set; } = [];
}
