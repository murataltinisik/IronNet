<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Caching.Redis

## Registration

- `void AddIronNetRedisCache(this IServiceCollection services, IConfiguration configuration)`: Registers Redis as ICacheService. Options: "IronNet:Services:Redis" (connection string name, key prefix), and the Redis IDistributedLock. The connection is opened lazily and keeps retrying in the background (AbortOnConnectFail = false): the application starts even while Redis is down, and cache calls fail fast until it is back, instead of the whole process refusing to start.
