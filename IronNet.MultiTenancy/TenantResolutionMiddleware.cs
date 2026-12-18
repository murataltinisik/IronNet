using System.Text.RegularExpressions;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.MultiTenancy;

/// <summary>
/// Optional check of a resolved tenant id: does the tenant exist, is it
/// active, may this user enter it? Register one to stop requests for unknown
/// or suspended tenants (they get 404) and users without a tenant claim from
/// picking any tenant through the header.
/// </summary>
public interface ITenantValidator
{
    Task<bool> IsValidAsync(string tenantId, HttpContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Finds the tenant of each request and stores it in ITenantContext. Runs
/// after UseAuthentication (the claim source needs the user). A signed-in
/// user whose token carries a tenant can never act in another tenant: a
/// header or subdomain naming a different one is refused with 403.
/// </summary>
public sealed partial class TenantResolutionMiddleware(RequestDelegate next, IOptions<MultiTenancyOptions> options)
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex ValidId();

    public async Task InvokeAsync(HttpContext context, TenantContext tenantContext)
    {
        var settings = options.Value;
        string? claimTenant = context.User.FindFirst(settings.ClaimType)?.Value;
        string? tenant = null;

        foreach (var source in settings.Sources)
        {
            tenant = source switch
            {
                TenantSource.Claim => claimTenant,
                TenantSource.Header => context.Request.Headers[settings.HeaderName].ToString(),
                TenantSource.Subdomain => FromHost(context.Request.Host.Host, settings),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(tenant)) break;
        }

        tenant = string.IsNullOrWhiteSpace(tenant) ? null : tenant.Trim();
        var localization = context.RequestServices.GetService<ILocalizationService>();
        string Text(string key, string fallback) => localization?.Translate(key) is { } t && t != key ? t : fallback;

        if (tenant is not null)
        {
            // Ids reach cache keys and logs: only a safe, short alphabet.
            if (!ValidId().IsMatch(tenant))
                throw new SafeException(Text("Exceptions.Tenant.Invalid", "The tenant id is not valid."));

            if (settings.Sources.Contains(TenantSource.Claim) && claimTenant is not null
                && !string.Equals(claimTenant, tenant, StringComparison.Ordinal))
                throw new ForbiddenException(Text("Exceptions.Tenant.Mismatch", "You cannot access this tenant."));

            var validator = context.RequestServices.GetService<ITenantValidator>();
            if (validator is not null && !await validator.IsValidAsync(tenant, context, context.RequestAborted))
                throw new NotFoundException(Text("Exceptions.Tenant.NotFound", "The tenant was not found."));
        }
        else if (settings.RequireTenant && !IsExcluded(context.Request.Path, settings))
        {
            throw new SafeException(Text("Exceptions.Tenant.Required", "A tenant is required for this request."));
        }

        tenantContext.Set(tenant);
        await next(context);
    }

    internal static string? FromHost(string host, MultiTenancyOptions settings)
    {
        if (string.IsNullOrEmpty(settings.RootDomain)) return null;
        string suffix = "." + settings.RootDomain.TrimStart('.');
        if (!host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;

        string label = host[..^suffix.Length];
        if (label.Length == 0 || label.Contains('.')) return null;   // only one level: a.b.example.com is not a tenant
        return settings.IgnoredSubdomains.Contains(label, StringComparer.OrdinalIgnoreCase) ? null : label.ToLowerInvariant();
    }

    private static bool IsExcluded(PathString path, MultiTenancyOptions settings)
        => settings.ExcludedPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
}
