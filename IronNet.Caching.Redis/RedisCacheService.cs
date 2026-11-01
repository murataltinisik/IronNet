using System.Text.Json;
using IronNet.Core.Interfaces;
using StackExchange.Redis;

namespace IronNet.Caching.Redis;

/// <summary>
/// Provides a Redis-backed implementation of <see cref="ICacheService"/>,
/// using <see cref="StackExchange.Redis"/> as the underlying client and
/// <see cref="System.Text.Json"/> for value serialization.
/// </summary>
public class RedisCacheService : ICacheService
{
    // The Redis database handle used to execute all cache commands.
    // Obtained once from the shared IConnectionMultiplexer, which itself
    // should be registered as a singleton in the DI container.
    private readonly IDatabase _database;

    public RedisCacheService(IConnectionMultiplexer connectionMultiplexer)
    {
        _database = connectionMultiplexer.GetDatabase();
    }

    /// <summary>
    /// Removes the value associated with the specified key, if it exists.
    /// </summary>
    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        // Maps directly to Redis' DEL command; no-ops silently if the key doesn't exist.
        => await _database.KeyDeleteAsync(key);

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        // SCAN-based iteration (via IServer.Keys) is used instead of the
        // KEYS command, which blocks the Redis server while it scans the
        // entire keyspace — unsafe for production workloads.
        var endpoints = _database.Multiplexer.GetEndPoints();
        var server = _database.Multiplexer.GetServer(endpoints.First());

        var keysToDelete = server.Keys(pattern: $"{prefix}*").ToArray();

        if (keysToDelete.Length > 0)
        {
            await _database.KeyDeleteAsync(keysToDelete);
        }
    }

    public async Task<long> IncrementAsync(string key, long amount = 1, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        // StringIncrementAsync (Redis' INCRBY) is atomic at the server level,
        // eliminating the read-then-write race condition that a manual
        // Get + Set pair would introduce under concurrent requests.
        long newValue = await _database.StringIncrementAsync(key, amount);

        // Only set the expiration when this increment created the key
        // (i.e. its value now equals the increment amount), so an existing
        // counter's TTL isn't repeatedly reset on every request.
        if (newValue == amount && expiration.HasValue)
        {
            await _database.KeyExpireAsync(key, expiration.Value);
        }

        return newValue;
    }
    
    /// <summary>
    /// Determines whether a value exists for the specified key.
    /// </summary>
    public async Task<bool> HasAsync(string key, CancellationToken cancellationToken = default)
        // Maps to Redis' EXISTS command.
        => await _database.KeyExistsAsync(key);

    /// <summary>
    /// Retrieves the value associated with the specified key, or <c>default</c>
    /// if no value exists.
    /// </summary>
    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        // Fetch the raw string value stored under this key (Redis' GET command).
        RedisValue redisValue = await _database.StringGetAsync(key);

        // A missing key returns an empty RedisValue rather than throwing,
        // so this check must happen before attempting to deserialize.
        if (redisValue.IsNullOrEmpty) return default;

        // Explicit cast to string resolves ambiguity between JsonSerializer's
        // string/ReadOnlySpan<byte>/ReadOnlySpan<char> Deserialize overloads.
        return JsonSerializer.Deserialize<T>((string)redisValue!);
    }

    /// <summary>
    /// Retrieves the value associated with the specified key and immediately
    /// removes it from the cache. Returns <c>default</c> if no value exists.
    /// </summary>
    public async Task<T?> PullAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        RedisValue redisValue = await _database.StringGetAsync(key);
        if (redisValue.IsNullOrEmpty) return default;

        // Delete only after a successful read, so the value is consumed exactly once.
        await _database.KeyDeleteAsync(key);
        return JsonSerializer.Deserialize<T>((string)redisValue!);
    }

    /// <summary>
    /// Stores a value under the specified key, optionally expiring it
    /// after the given duration. If no expiration is provided, the value
    /// persists until explicitly removed.
    /// </summary>
    public async Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        // Serialize to JSON since Redis only stores strings/bytes, not arbitrary objects.
        string serializedValue = JsonSerializer.Serialize(value);

        // Expiration only has an implicit conversion from non-nullable TimeSpan,
        // so we must unwrap the nullable TimeSpan ourselves. A null expiration
        // maps to Expiration.Default (no expiry set).
        Expiration expiry = expiration.HasValue ? expiration.Value : Expiration.Default;

        // StringSetAsync's third parameter already accepts TimeSpan? directly;
        // passing null here means the key never expires.
        await _database.StringSetAsync(key, serializedValue, expiry);
    }

    /// <summary>
    /// Retrieves the value for the given key if it exists; otherwise invokes
    /// <paramref name="factory"/> to compute the value, stores it with the
    /// given expiration, and returns it.
    /// </summary>
    public async Task<T?> RememberAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        RedisValue redisValue = await _database.StringGetAsync(key);

        if (redisValue.IsNullOrEmpty)
        {
            // Expiration only has an implicit conversion from non-nullable TimeSpan,
            // so we must unwrap the nullable TimeSpan ourselves. A null expiration
            // maps to Expiration.Default (no expiry set).
            Expiration expiry = expiration.HasValue ? expiration.Value : Expiration.Default;

            // Cache miss: compute the value via the factory, persist it,
            // and return it directly (avoids a redundant round-trip to Redis).
            T value = await factory();
            await _database.StringSetAsync(key, JsonSerializer.Serialize(value), expiry);
            return value;
        }

        // Cache hit: deserialize and return the existing value.
        return JsonSerializer.Deserialize<T>((string)redisValue!);
    }

    /// <summary>
    /// Retrieves the value for the given key if it exists; otherwise invokes
    /// <paramref name="factory"/> to compute the value and stores it
    /// permanently (no expiration).
    /// </summary>
    public async Task<T?> RememberForeverAsync<T>(string key, Func<Task<T>> factory, CancellationToken cancellationToken = default)
        // Delegates to RememberAsync with a null expiration, avoiding duplicated logic.
        => await RememberAsync(key, factory, expiration: null, cancellationToken);
    
    /// <summary>
    /// Sends a lightweight ping to the underlying cache store and returns
    /// <c>true</c> if a response is received; otherwise <c>false</c>.
    /// </summary>
    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _database.PingAsync() >= TimeSpan.Zero;
        }
        catch
        {
            return false;
        }
    }
}