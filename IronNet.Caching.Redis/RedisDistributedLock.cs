using IronNet.Core.Locking;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace IronNet.Caching.Redis;

/// <summary>
/// <see cref="IDistributedLock"/> on one Redis: SET NX PX to take, Lua compare-and-delete to
/// release and compare-and-expire to renew, so a holder whose lock expired can never remove
/// or prolong the next holder's. Keys: "{KeyPrefix}ironnet:lock:{name}" and
/// "{KeyPrefix}ironnet:lock-fence:{name}". On a Redis that fails over, a lock may be lost
/// with the primary: use the fencing token where that matters.
/// </summary>
public sealed class RedisDistributedLock : DistributedLockBase
{
    private const string ReleaseScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then return redis.call('DEL', KEYS[1]) end
        return 0
        """;

    private const string ExtendScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then return redis.call('PEXPIRE', KEYS[1], ARGV[2]) end
        return 0
        """;

    // Fences outlive locks by far, but are not kept forever for names that are no longer used.
    private const string FenceScript = """
        local value = redis.call('INCR', KEYS[1])
        redis.call('PEXPIRE', KEYS[1], ARGV[1])
        return value
        """;

    private static readonly TimeSpan FenceLifetime = TimeSpan.FromDays(30);

    private readonly IDatabase _database;
    private readonly string _prefix;

    public RedisDistributedLock(IConnectionMultiplexer connection, IOptions<RedisOptions> options, TimeProvider? time = null)
        : base(time)
    {
        _database = connection.GetDatabase();
        _prefix = options.Value.KeyPrefix;
    }

    private RedisKey LockKey(string name) => $"{_prefix}ironnet:lock:{name}";

    protected override Task<bool> TryTakeAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken)
        => _database.StringSetAsync(LockKey(name), token, lifetime, When.NotExists);

    protected override Task ReleaseAsync(string name, string token)
        => _database.ScriptEvaluateAsync(ReleaseScript, [LockKey(name)], [token]);

    protected override async Task<bool> ExtendAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken)
        => (long)await _database.ScriptEvaluateAsync(ExtendScript, [LockKey(name)], [token, (long)lifetime.TotalMilliseconds]) == 1;

    protected override async Task<long> NextFenceAsync(string name, CancellationToken cancellationToken)
        => (long)await _database.ScriptEvaluateAsync(FenceScript, [(RedisKey)$"{_prefix}ironnet:lock-fence:{name}"], [(long)FenceLifetime.TotalMilliseconds]);
}
