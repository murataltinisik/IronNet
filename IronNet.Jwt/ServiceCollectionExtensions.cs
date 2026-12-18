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
        services.AddScoped<IJwtService, JwtService>();
    }
}