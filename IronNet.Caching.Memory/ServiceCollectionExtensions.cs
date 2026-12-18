using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Caching.Memory;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the in-process cache as ICacheService (singleton: the data
    /// lives in this instance). Use instead of AddIronNetRedisCache for local
    /// development, single-server setups and tests.
    /// </summary>
    public static void AddIronNetMemoryCache(this IServiceCollection services)
    {
        services.AddSingleton<ICacheService, MemoryCacheService>();
    }
}
