<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.MultiTenancy

## Registration

- `IServiceCollection AddIronNetMultiTenancy(this IServiceCollection services, IConfiguration configuration, Action<MultiTenancyOptions>? configure = null)`: Registers ITenantContext (scoped) and the resolver options ("IronNet:MultiTenancy"). Then: `app.UseIronNetMultiTenancy()` after UseAuthentication, ITenantDbContext on the DbContext and ApplyIronNetMultiTenancy in OnModelCreating.
- `IApplicationBuilder UseIronNetMultiTenancy(this IApplicationBuilder app)`: Adds the tenant resolver; place it after UseAuthentication and before the endpoints.

## `ITenantValidator`

Optional check of a resolved tenant id: does the tenant exist, is it active, may this user enter it? Register one to stop requests for unknown or suspended tenants (they get 404) and users without a tenant claim from picking any tenant through the header.

- `Task<bool> IsValidAsync(string tenantId, HttpContext context, CancellationToken cancellationToken)`
