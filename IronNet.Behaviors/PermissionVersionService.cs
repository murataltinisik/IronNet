using IronNet.Core.Caching;
using IronNet.Core.Interfaces;

namespace IronNet.Behaviors;

/// <summary>
/// <see cref="IPermissionVersionService"/> on ICacheService: a counter per
/// user plus a global counter. The version string is "{user}.{global}".
/// </summary>
public sealed class PermissionVersionService(ICacheService cache) : IPermissionVersionService
{
    // Longer than any token lifetime. If a counter expires anyway, tokens
    // carrying the old value mismatch and get refreshed: the safe direction.
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    public async Task<string> GetVersionAsync(string userId, CancellationToken cancellationToken = default)
    {
        long user = await cache.GetAsync<long>(CacheKeys.PermissionVersion(userId), cancellationToken);
        long global = await cache.GetAsync<long>(CacheKeys.PermissionVersionGlobal, cancellationToken);
        return $"{user}.{global}";
    }

    public Task InvalidateUserAsync(string userId, CancellationToken cancellationToken = default)
        => cache.IncrementAsync(CacheKeys.PermissionVersion(userId), 1, Lifetime, cancellationToken);

    public Task InvalidateAllAsync(CancellationToken cancellationToken = default)
        => cache.IncrementAsync(CacheKeys.PermissionVersionGlobal, 1, Lifetime, cancellationToken);
}
