using IronNet.Core.Interfaces;
using IronNet.Utilities.Slug;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Utilities;

/// <summary>
/// Provides extension methods for registering IronNet's utility services
/// (e.g. slug generation) with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all utility services provided by this package. These
    /// services are pure, dependency-free implementations (no external
    /// technologies such as databases or third-party APIs), so no
    /// configuration is required.
    /// </summary>
    public static void AddIronNetUtilities(this IServiceCollection services)
    {
        // Stateless and side-effect free, so a singleton lifetime is safe
        // and avoids unnecessary re-instantiation per request.
        services.AddSingleton<ISlugGenerator, SlugGenerator>();
    }
}