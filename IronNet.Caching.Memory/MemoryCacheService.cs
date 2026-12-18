using System.Collections.Concurrent;
using System.Text.Json;
using IronNet.Core.Interfaces;

namespace IronNet.Caching.Memory;

/// <summary>
/// In-process <see cref="ICacheService"/>: for development without Redis,
/// single-server deployments and tests. Values are stored as JSON, exactly
/// like the Redis implementation, so code behaves the same with both (a
/// cached object is a copy, never a shared reference).
/// <para>
/// Not shared between processes: with more than one server instance, rate
/// limits, locks, refresh tokens and maintenance mode would be per instance.
/// Use Redis there.
/// </para>
/// </summary>
public class MemoryCacheService : ICacheService
{
    private sealed record Entry(string Json, DateTimeOffset? ExpiresAt)
    {
        public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } at && at <= now;
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    public MemoryCacheService() : this(TimeProvider.System) { }

    /// <param name="time">Injectable clock, so tests can move time forward.</param>
    public MemoryCacheService(TimeProvider time) => _time = time;

    private DateTimeOffset Now => _time.GetUtcNow();

    private DateTimeOffset? ExpiryOf(TimeSpan? expiration)
        => expiration.HasValue ? Now.Add(expiration.Value) : null;

    private bool TryGetLive(string key, out Entry entry)
    {
        if (_entries.TryGetValue(key, out entry!) && !entry.IsExpired(Now)) return true;

        if (entry is not null) _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
        entry = null!;
        return false;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        _entries.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        foreach (string key in _entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
            _entries.TryRemove(key, out _);

        return Task.CompletedTask;
    }

    public Task<bool> HasAsync(string key, CancellationToken cancellationToken = default)
        => Task.FromResult(TryGetLive(key, out _));

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
        => Task.FromResult(TryGetLive(key, out var entry) ? JsonSerializer.Deserialize<T>(entry.Json) : default);

    public Task<long> IncrementAsync(string key, long amount = 1, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        var updated = _entries.AddOrUpdate(
            key,
            _ => new Entry(amount.ToString(), ExpiryOf(expiration)),
            (_, current) => current.IsExpired(Now)
                ? new Entry(amount.ToString(), ExpiryOf(expiration))
                : current with { Json = (long.Parse(current.Json) + amount).ToString(), ExpiresAt = current.ExpiresAt ?? ExpiryOf(expiration) });

        return Task.FromResult(long.Parse(updated.Json));
    }

    public Task<T?> PullAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        bool found = _entries.TryRemove(key, out var entry) && !entry.IsExpired(Now);
        return Task.FromResult(found ? JsonSerializer.Deserialize<T>(entry!.Json) : default);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        _entries[key] = new Entry(JsonSerializer.Serialize(value), ExpiryOf(expiration));
        return Task.CompletedTask;
    }

    public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan expiration, CancellationToken cancellationToken = default)
    {
        var candidate = new Entry(JsonSerializer.Serialize(value), ExpiryOf(expiration));

        while (true)
        {
            if (_entries.TryAdd(key, candidate)) return Task.FromResult(true);

            if (_entries.TryGetValue(key, out var existing))
            {
                if (!existing.IsExpired(Now)) return Task.FromResult(false);
                // Replace an expired entry atomically; retry if someone else won.
                if (_entries.TryUpdate(key, candidate, existing)) return Task.FromResult(true);
            }
        }
    }

    /// <summary>Per-key lock: concurrent callers for a missing key run the factory once.</summary>
    public async Task<T?> RememberAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        if (TryGetLive(key, out var entry)) return JsonSerializer.Deserialize<T>(entry.Json);

        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);

        try
        {
            if (TryGetLive(key, out entry)) return JsonSerializer.Deserialize<T>(entry.Json);

            T value = await factory();
            _entries[key] = new Entry(JsonSerializer.Serialize(value), ExpiryOf(expiration));
            return value;
        }
        finally
        {
            gate.Release();
            // Drop idle locks so the dictionary does not grow with every key ever
            // used. A racing caller may then create a second lock and run the
            // factory once more: harmless, only a missed de-duplication.
            if (gate.CurrentCount == 1) _locks.TryRemove(new KeyValuePair<string, SemaphoreSlim>(key, gate));
        }
    }

    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<T?> RememberForeverAsync<T>(string key, Func<Task<T>> factory, CancellationToken cancellationToken = default)
        => RememberAsync(key, factory, expiration: null, cancellationToken);
}
