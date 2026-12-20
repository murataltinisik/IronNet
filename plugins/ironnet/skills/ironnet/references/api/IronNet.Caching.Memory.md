<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Caching.Memory

## Registration

- `void AddIronNetMemoryCache(this IServiceCollection services)`: Registers the in-process cache as ICacheService (singleton: the data lives in this instance) and a one-process IDistributedLock. Use instead of AddIronNetRedisCache for local development, single-server setups and tests.
