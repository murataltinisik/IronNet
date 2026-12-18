using IronNet.Core.Caching;
using IronNet.Core.Interfaces;
using IronNet.Core.Sessions;
using Microsoft.Extensions.Options;

namespace IronNet.Jwt;

/// <summary>
/// Keeps each user's session list in the cache. JwtService writes to it when a
/// refresh token is stored (login) or rotated (refresh); SessionService reads it.
/// <para>
/// The list is read-modify-write like the token family list. A lost update
/// only loses a "last seen" time or hides a session from the list; it never
/// keeps a revoked session alive, because revocation is the family marker.
/// </para>
/// </summary>
public class SessionStore(
    ICacheService cache,
    IOptions<JwtOptions> options,
    IIpService? ip = null,
    IUserAgentService? userAgents = null,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private TimeSpan Lifetime => TimeSpan.FromDays(options.Value.RefreshTokenExpirationInDays);

    /// <summary>Records a login or refresh of <paramref name="familyId"/> from the current request.</summary>
    public async Task TouchAsync(string userId, string familyId, CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow();
        var sessions = await ReadAsync(userId, cancellationToken);
        var session = sessions.FirstOrDefault(s => s.Id == familyId);

        if (session is null)
        {
            session = new UserSession { Id = familyId, UserId = userId, CreatedAt = now };
            sessions.Add(session);
        }

        // The device is that of the latest request: a refresh from a new
        // network is what the user wants to see in the list.
        string? agent = ip?.GetUserAgent();
        session.IpAddress = ip?.GetIpAddress() ?? session.IpAddress;
        if (!string.IsNullOrEmpty(agent))
        {
            session.UserAgent = agent;
            session.Device = userAgents?.GetDeviceType(agent);
            session.Browser = userAgents?.GetBrowser(agent);
            session.OperatingSystem = userAgents?.GetOperatingSystem(agent);
        }
        session.LastSeenAt = now;

        await WriteAsync(userId, sessions, cancellationToken);
    }

    /// <summary>Sessions that are neither expired nor revoked; dead ones are pruned from the stored list.</summary>
    public async Task<List<UserSession>> ActiveAsync(string userId, CancellationToken cancellationToken = default)
    {
        var sessions = await ReadAsync(userId, cancellationToken);
        var cutoff = _clock.GetUtcNow() - Lifetime;
        var active = new List<UserSession>(sessions.Count);

        foreach (var session in sessions)
        {
            if (session.LastSeenAt < cutoff) continue;
            if (await cache.HasAsync(CacheKeys.TokenFamilyRevokedKey(session.Id), cancellationToken)) continue;
            active.Add(session);
        }

        if (active.Count != sessions.Count)
            await WriteAsync(userId, active, cancellationToken);

        return active;
    }

    public async Task RemoveAsync(string userId, IReadOnlyCollection<string> sessionIds, CancellationToken cancellationToken = default)
    {
        var sessions = await ReadAsync(userId, cancellationToken);
        if (sessions.RemoveAll(s => sessionIds.Contains(s.Id)) > 0)
            await WriteAsync(userId, sessions, cancellationToken);
    }

    private async Task<List<UserSession>> ReadAsync(string userId, CancellationToken cancellationToken)
        => await cache.GetAsync<List<UserSession>>(CacheKeys.UserSessions(userId), cancellationToken) ?? [];

    private Task WriteAsync(string userId, List<UserSession> sessions, CancellationToken cancellationToken)
        => sessions.Count == 0
            ? cache.RemoveAsync(CacheKeys.UserSessions(userId), cancellationToken)
            : cache.SetAsync(CacheKeys.UserSessions(userId), sessions, Lifetime, cancellationToken);
}
