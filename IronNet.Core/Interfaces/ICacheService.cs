namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a technology-agnostic contract for caching operations,
/// allowing the underlying cache provider (Redis, in-memory, etc.)
/// to be swapped without affecting consuming code.
/// </summary>
public interface ICacheService
{
    /// <summary>
    /// Removes the value associated with the specified key, if it exists.
    /// </summary>
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes all cached entries whose key starts with the given prefix
    /// (e.g. "categories:" removes "categories:page-1", "categories:page-2", etc.).
    /// </summary>
    Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Determines whether a value exists for the specified key.
    /// </summary>
    Task<bool> HasAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the value associated with the specified key, or <c>null</c>
    /// if no value exists.
    /// </summary>
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically increments the integer value stored at the given key by
    /// the specified amount, creating the key with an initial value of
    /// <paramref name="amount"/> if it doesn't already exist. If
    /// <paramref name="expiration"/> is provided and the key did not
    /// previously exist, the expiration is applied to the newly created key.
    /// </summary>
    /// <returns>The value after incrementing.</returns>
    Task<long> IncrementAsync(string key, long amount = 1, TimeSpan? expiration = null, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Retrieves the value associated with the specified key and immediately
    /// removes it from the cache. Returns <c>null</c> if no value exists.
    /// </summary>
    Task<T?> PullAsync<T>(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a value under the specified key, optionally expiring it
    /// after the given duration. If no expiration is provided, the value
    /// persists until explicitly removed.
    /// </summary>
    Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the value for the given key if it exists; otherwise invokes
    /// <paramref name="factory"/> to compute the value, stores it with the
    /// given expiration, and returns it.
    /// </summary>
    Task<T?> RememberAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the underlying cache store is reachable.
    /// </summary>
    Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Retrieves the value for the given key if it exists; otherwise invokes
    /// <paramref name="factory"/> to compute the value and stores it
    /// permanently (no expiration).
    /// </summary>
    Task<T?> RememberForeverAsync<T>(string key, Func<Task<T>> factory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="value"/> only if <paramref name="key"/> does not
    /// exist yet, as one atomic operation (Redis: SET NX). Exactly one of
    /// several concurrent callers gets <c>true</c>, which makes it the
    /// building block for distributed locks ("only one request may run this"),
    /// single-use tokens and the idempotency guard.
    /// <para>
    /// The default body is NOT atomic (check, then set) and exists only so
    /// older ICacheService implementations keep compiling; every
    /// implementation shipped with IronNet overrides it.
    /// </para>
    /// </summary>
    /// <returns><c>true</c> when the value was stored; <c>false</c> when the key already existed.</returns>
    async Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan expiration, CancellationToken cancellationToken = default)
    {
        if (await HasAsync(key, cancellationToken)) return false;
        await SetAsync(key, value, expiration, cancellationToken);
        return true;
    }
}
