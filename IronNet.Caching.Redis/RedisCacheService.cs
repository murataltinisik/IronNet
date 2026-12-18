using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace IronNet.Caching.Redis;

/// <summary>
/// Redis implementation of <see cref="ICacheService"/>. Values are stored as
/// JSON strings. StackExchange.Redis does not accept cancellation tokens per
/// command, so cancellation is honoured before each call.
/// </summary>
public class RedisCacheService : ICacheService
{
    // INCRBY and EXPIRE in one script: if the process dies between the two
    // separate commands the key would never expire (a permanent ban/counter).
    private const string IncrementScript = """
        local value = redis.call('INCRBY', KEYS[1], ARGV[1])
        if tonumber(ARGV[2]) > 0 and redis.call('PTTL', KEYS[1]) == -1 then
            redis.call('PEXPIRE', KEYS[1], ARGV[2])
        end
        return value
        """;

    private const int ScanPageSize = 500;
    private static readonly TimeSpan LockLifetime = TimeSpan.FromSeconds(30);

    private readonly IConnectionMultiplexer _connection;
    private readonly IDatabase _database;
    private readonly RedisOptions _options;

    public RedisCacheService(IConnectionMultiplexer connectionMultiplexer)
        : this(connectionMultiplexer, Options.Create(new RedisOptions())) { }

    public RedisCacheService(IConnectionMultiplexer connectionMultiplexer, IOptions<RedisOptions> options)
    {
        _connection = connectionMultiplexer;
        _options = options.Value;
        _database = connectionMultiplexer.GetDatabase();
    }

    private RedisKey Key(string key) => _options.KeyPrefix + key;

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _database.KeyDeleteAsync(Key(key));
    }

    /// <summary>
    /// Deletes every key starting with the prefix on every primary node (a
    /// cluster spreads keys over several). Uses incremental SCAN, never KEYS,
    /// so Redis is not blocked, and deletes in pages.
    /// </summary>
    public async Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        string pattern = EscapeGlob(_options.KeyPrefix + prefix) + "*";

        foreach (var endpoint in _connection.GetEndPoints())
        {
            var server = _connection.GetServer(endpoint);
            if (!server.IsConnected || server.IsReplica) continue;

            var page = new List<RedisKey>(ScanPageSize);

            await foreach (var key in server.KeysAsync(_database.Database, pattern, ScanPageSize).WithCancellation(cancellationToken))
            {
                page.Add(key);
                if (page.Count < ScanPageSize) continue;

                await DeleteKeysAsync(page);
                page.Clear();
            }

            if (page.Count > 0) await DeleteKeysAsync(page);
        }
    }

    public async Task<long> IncrementAsync(string key, long amount = 1, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        long expiryMs = expiration.HasValue ? (long)expiration.Value.TotalMilliseconds : 0;
        var result = await _database.ScriptEvaluateAsync(IncrementScript, [Key(key)], [amount, expiryMs]);
        return (long)result;
    }

    public async Task<bool> HasAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _database.KeyExistsAsync(Key(key));
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RedisValue redisValue = await _database.StringGetAsync(Key(key));
        return Deserialize<T>(redisValue);
    }

    /// <summary>Reads and deletes in one atomic GETDEL: two callers can never both pull the same value.</summary>
    public async Task<T?> PullAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RedisValue redisValue = await _database.StringGetDeleteAsync(Key(key));
        return Deserialize<T>(redisValue);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Expiration expiry = expiration.HasValue ? expiration.Value : Expiration.Default;
        await _database.StringSetAsync(Key(key), JsonSerializer.Serialize(value), expiry);
    }

    public async Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan expiration, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _database.StringSetAsync(Key(key), JsonSerializer.Serialize(value), expiration, When.NotExists);
    }

    /// <summary>
    /// Cache-aside with stampede protection: when the key is missing, only
    /// one caller (the one that wins a short-lived lock) runs the factory;
    /// the others wait for its result instead of all hitting the database at
    /// once. If the winner is slow or dies, waiters fall back to running the
    /// factory themselves after StampedeWaitMilliseconds.
    /// </summary>
    public async Task<T?> RememberAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        RedisValue redisValue = await _database.StringGetAsync(Key(key));
        if (!redisValue.IsNullOrEmpty) return Deserialize<T>(redisValue);

        string lockKey = $"{key}:lock";
        string lockToken = Guid.NewGuid().ToString("N");
        bool ownsLock = await _database.StringSetAsync(Key(lockKey), lockToken, LockLifetime, When.NotExists);

        if (!ownsLock)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(_options.StampedeWaitMilliseconds);
            int delay = 25;

            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(delay, cancellationToken);
                redisValue = await _database.StringGetAsync(Key(key));
                if (!redisValue.IsNullOrEmpty) return Deserialize<T>(redisValue);
                delay = Math.Min(delay * 2, 250);
            }
        }

        try
        {
            T value = await factory();
            Expiration expiry = expiration.HasValue ? expiration.Value : Expiration.Default;
            await _database.StringSetAsync(Key(key), JsonSerializer.Serialize(value), expiry);
            return value;
        }
        finally
        {
            if (ownsLock)
            {
                // Delete only our own lock (it may have expired and been taken by someone else).
                await _database.ScriptEvaluateAsync(
                    "if redis.call('GET', KEYS[1]) == ARGV[1] then return redis.call('DEL', KEYS[1]) else return 0 end",
                    [Key(lockKey)], [lockToken]);
            }
        }
    }

    public async Task<T?> RememberForeverAsync<T>(string key, Func<Task<T>> factory, CancellationToken cancellationToken = default)
        => await RememberAsync(key, factory, expiration: null, cancellationToken);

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

    private async Task DeleteKeysAsync(List<RedisKey> keys)
    {
        // Keys from SCAN already carry the prefix, so they go to Redis as-is.
        // One DEL per key: in a cluster a multi-key DEL fails across slots.
        await Task.WhenAll(keys.Select(k => _database.KeyDeleteAsync(k)));
    }

    private static T? Deserialize<T>(RedisValue value)
        => value.IsNullOrEmpty ? default : JsonSerializer.Deserialize<T>((string)value!);

    /// <summary>Glob characters in a prefix must match literally, not as wildcards.</summary>
    private static string EscapeGlob(string value)
        => value.Replace("\\", "\\\\").Replace("*", "\\*").Replace("?", "\\?").Replace("[", "\\[").Replace("]", "\\]");
}
