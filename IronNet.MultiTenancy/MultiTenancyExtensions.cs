using IronNet.Core.Options;
using IronNet.Core.MultiTenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.MultiTenancy;

public static class MultiTenancyServiceExtensions
{
    /// <summary>
    /// Registers ITenantContext (scoped) and the resolver options
    /// ("IronNet:MultiTenancy"). Then: <c>app.UseIronNetMultiTenancy()</c>
    /// after UseAuthentication, ITenantDbContext on the DbContext and
    /// ApplyIronNetMultiTenancy in OnModelCreating.
    /// </summary>
    public static IServiceCollection AddIronNetMultiTenancy(this IServiceCollection services, IConfiguration configuration, Action<MultiTenancyOptions>? configure = null)
    {
        services.AddIronNetOptions<MultiTenancyOptions>(configuration, "IronNet:MultiTenancy");
        if (configure is not null) services.PostConfigure(configure);

        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        return services;
    }

    /// <summary>Adds the tenant resolver; place it after UseAuthentication and before the endpoints.</summary>
    public static IApplicationBuilder UseIronNetMultiTenancy(this IApplicationBuilder app)
        => app.UseMiddleware<TenantResolutionMiddleware>();
}
