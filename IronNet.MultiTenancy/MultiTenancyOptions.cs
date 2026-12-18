namespace IronNet.MultiTenancy;

/// <summary>Where the tenant of a request may come from, in <see cref="MultiTenancyOptions.Sources"/> order.</summary>
public enum TenantSource
{
    /// <summary>A claim of the signed-in user (<see cref="MultiTenancyOptions.ClaimType"/>); cannot be forged.</summary>
    Claim,
    /// <summary>A request header (<see cref="MultiTenancyOptions.HeaderName"/>).</summary>
    Header,
    /// <summary>The first label of the host under <see cref="MultiTenancyOptions.RootDomain"/>: acme.example.com → "acme".</summary>
    Subdomain
}

/// <summary>Bound from "IronNet:MultiTenancy".</summary>
public class MultiTenancyOptions
{
    /// <summary>Sources tried in order; the first that yields a tenant wins.</summary>
    public List<TenantSource> Sources { get; set; } = [TenantSource.Claim, TenantSource.Header];

    public string ClaimType { get; set; } = "tenant_id";

    public string HeaderName { get; set; } = "X-Tenant";

    /// <summary>Required for <see cref="TenantSource.Subdomain"/>, e.g. "example.com".</summary>
    public string? RootDomain { get; set; }

    /// <summary>Subdomains that are not tenants ("www", "api"…).</summary>
    public List<string> IgnoredSubdomains { get; set; } = ["www", "api", "app"];

    /// <summary>Reject requests without a tenant (400), except <see cref="ExcludedPaths"/>.</summary>
    public bool RequireTenant { get; set; }

    /// <summary>Path prefixes that never need a tenant (health checks, API docs, login of host admins…).</summary>
    public List<string> ExcludedPaths { get; set; } = ["/health", "/openapi", "/scalar"];
}
