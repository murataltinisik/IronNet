using System.Reflection;
using IronNet.Core.Interfaces;
using IronNet.Utilities.RandomString;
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
        services.AddSingleton<IRandomStringService, RandomStringService>();
    }
    
    /// <summary>
    /// Scans the given assembly for non-abstract classes marked with
    /// <typeparamref name="TAttribute"/> and registers each one with the
    /// specified lifetime, using the class itself as both the service
    /// and implementation type.
    /// </summary>
    /// <typeparam name="TAttribute">The marker attribute to scan for.</typeparam>
    /// <param name="services">The service collection to register into.</param>
    /// <param name="assembly">The assembly to scan.</param>
    /// <param name="lifetime">The service lifetime to register each match with.</param>
    public static IServiceCollection AddClassesWithAttribute<TAttribute>(
        this IServiceCollection services,
        Assembly assembly,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TAttribute : Attribute
    {
        var matchingTypes = assembly
            .GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract)
            .Where(type => type.GetCustomAttribute<TAttribute>() is not null);

        foreach (var type in matchingTypes)
        {
            services.Add(new ServiceDescriptor(type, type, lifetime));
        }

        return services;
    }
}