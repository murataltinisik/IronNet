using IronNet.Core.Sessions;
using Microsoft.Extensions.Options;
using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Jwt;

/// <summary>
/// Provides extension methods for registering IronNet's JWT token service
/// with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="JwtService"/> along with its configuration,
    /// bound from the consuming application's configuration.
    /// </summary>
    public static void AddIronNetJwt(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<JwtOptions>(configuration, "IronNet:Services:Jwt");

        // Stateless — token generation/validation depends only on the
        // fixed configuration values, so a singleton avoids unnecessary
        // re-instantiation per request.
        services.AddScoped<SessionStore>(sp => new SessionStore(
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IOptions<JwtOptions>>(),
            sp.GetService<IIpService>(),
            sp.GetService<IUserAgentService>(),
            sp.GetService<TimeProvider>()));

        // A factory instead of constructor selection: optional dependencies
        // (localization, session store) must be passed even when the container
        // would prefer a shorter constructor.
        services.AddScoped<IJwtService>(sp => new JwtService(
            sp.GetRequiredService<IOptions<JwtOptions>>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetService<ILocalizationService>(),
            sp.GetRequiredService<SessionStore>()));

        services.AddScoped<ISessionService>(sp => new SessionService(
            sp.GetRequiredService<SessionStore>(),
            sp.GetRequiredService<IJwtService>(),
            sp.GetService<ICurrentUserService>()));
    }

    /// <summary>
    /// Admin impersonation (<see cref="IImpersonationService"/>), settings from
    /// "IronNet:Impersonation". Needs AddIronNetJwt and a cache.
    /// </summary>
    public static void AddIronNetImpersonation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<IronNet.Core.Impersonation.ImpersonationOptions>(configuration, "IronNet:Impersonation");
        services.AddScoped<IImpersonationService, ImpersonationService>();
    }
}
