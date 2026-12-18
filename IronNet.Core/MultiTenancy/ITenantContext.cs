namespace IronNet.Core.MultiTenancy;

/// <summary>
/// An entity that belongs to one tenant (customer/organization) of a
/// multi-tenant application. With ApplyIronNetMultiTenancy every query on it
/// is filtered to the current tenant, and new rows get the current tenant's
/// id automatically: handlers never write "where TenantId == ...".
/// </summary>
public interface ITenantEntity
{
    /// <summary>Set by the framework on insert; cannot be changed afterwards.</summary>
    string TenantId { get; set; }
}

/// <summary>
/// The tenant of the current request or job. Filled by the tenant middleware
/// (claim, header or subdomain; see AddIronNetMultiTenancy); background work
/// that runs for a tenant sets it with <see cref="Use"/>.
/// </summary>
public interface ITenantContext
{
    /// <summary>The current tenant's id; null when the request has no tenant.</summary>
    string? TenantId { get; }

    bool HasTenant => !string.IsNullOrEmpty(TenantId);

    /// <summary>
    /// Switches to <paramref name="tenantId"/> until the returned scope is
    /// disposed, e.g. in a job that processes each tenant in turn:
    /// <c>using (tenantContext.Use(tenant.Id)) { ... }</c>
    /// </summary>
    IDisposable Use(string? tenantId);
}

/// <summary>Default <see cref="ITenantContext"/>: one instance per request/scope.</summary>
public sealed class TenantContext : ITenantContext
{
    public string? TenantId { get; private set; }

    /// <summary>Sets the tenant for the rest of the scope (used by the resolver middleware).</summary>
    public void Set(string? tenantId) => TenantId = string.IsNullOrWhiteSpace(tenantId) ? null : tenantId.Trim();

    public IDisposable Use(string? tenantId)
    {
        string? previous = TenantId;
        Set(tenantId);
        return new Restore(this, previous);
    }

    private sealed class Restore(TenantContext context, string? previous) : IDisposable
    {
        public void Dispose() => context.TenantId = previous;
    }
}
