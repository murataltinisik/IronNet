using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace IronNet.Caching.Redis;

/// <summary>
/// Provides extension methods for registering IronNet's Redis-backed
/// caching service with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared Redis connection and <see cref="RedisCacheService"/>.
    /// </summary>
    public static void AddIronNetRedisCache(this IServiceCollection services, IConfiguration configuration)
    {
        // ConnectionMultiplexer is expensive to create and is designed by
        // StackExchange.Redis to be shared across the entire application
        // lifetime rather than reopened per request.
        services.AddSingleton<IConnectionMultiplexer>(sp =>
            ConnectionMultiplexer.Connect(configuration.GetConnectionString("RedisServer")!));

        services.AddScoped<ICacheService, RedisCacheService>();
    }
}