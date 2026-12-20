using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using IronNet.Core.Locking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace IronNet.Caching.Redis;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers Redis as ICacheService. Options: "IronNet:Services:Redis"
    /// (connection string name, key prefix), and the Redis IDistributedLock. The connection is opened lazily
    /// and keeps retrying in the background (AbortOnConnectFail = false): the
    /// application starts even while Redis is down, and cache calls fail fast
    /// until it is back, instead of the whole process refusing to start.
    /// </summary>
    public static void AddIronNetRedisCache(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<RedisOptions>(configuration, "IronNet:Services:Redis");

        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<RedisOptions>>().Value;
            string connectionString = configuration.GetConnectionString(options.ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{options.ConnectionStringName}' is not configured.");

            var redisConfiguration = ConfigurationOptions.Parse(connectionString);
            redisConfiguration.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(redisConfiguration);
        });

        services.AddScoped<ICacheService, RedisCacheService>();
        services.AddSingleton<IDistributedLock, RedisDistributedLock>();
    }
}
