using System.Collections.Concurrent;
using IronNet.Core.Locking;

namespace IronNet.Caching.Memory;

/// <summary>
/// <see cref="IDistributedLock"/> for one process: development, tests and single-server
/// setups. With several instances use the Redis lock, or each instance locks only itself.
/// </summary>
public sealed class MemoryDistributedLock(TimeProvider? time = null) : DistributedLockBase(time)
{
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _locks = new();
    private readonly ConcurrentDictionary<string, long> _fences = new();

    protected override Task<bool> TryTakeAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var now = Time.GetUtcNow();
        var entry = (token, now + lifetime);
        while (true)
        {
            if (_locks.TryAdd(name, entry)) return Task.FromResult(true);
            if (!_locks.TryGetValue(name, out var existing)) continue;
            if (existing.ExpiresAt > now) return Task.FromResult(false);
            if (_locks.TryUpdate(name, entry, existing)) return Task.FromResult(true);
        }
    }

    protected override Task ReleaseAsync(string name, string token)
    {
        if (_locks.TryGetValue(name, out var existing) && existing.Token == token)
            _locks.TryRemove(new KeyValuePair<string, (string, DateTimeOffset)>(name, existing));
        return Task.CompletedTask;
    }

    protected override Task<bool> ExtendAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var now = Time.GetUtcNow();
        while (_locks.TryGetValue(name, out var existing))
        {
            if (existing.Token != token || existing.ExpiresAt <= now) return Task.FromResult(false);
            if (_locks.TryUpdate(name, (token, now + lifetime), existing)) return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    protected override Task<long> NextFenceAsync(string name, CancellationToken cancellationToken)
        => Task.FromResult(_fences.AddOrUpdate(name, 1, (_, value) => value + 1));
}
