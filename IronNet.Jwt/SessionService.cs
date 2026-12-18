using IronNet.Core.Interfaces;
using IronNet.Core.Sessions;

namespace IronNet.Jwt;

/// <summary>
/// Session list and remote sign-out on top of refresh token families.
/// Revoking a session revokes its family: its refresh token stops working at
/// once, and its access token too when UserVerificationBehavior runs (it
/// checks the family marker); otherwise the access token lives until it expires.
/// </summary>
public class SessionService(SessionStore store, IJwtService jwt, ICurrentUserService? currentUser = null) : ISessionService
{
    public async Task<IReadOnlyList<UserSession>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        var sessions = await store.ActiveAsync(userId, cancellationToken);
        string? current = currentUser?.UserId == userId ? currentUser.FamilyId : null;

        foreach (var session in sessions)
            session.IsCurrent = session.Id == current;

        return sessions.OrderByDescending(s => s.IsCurrent).ThenByDescending(s => s.LastSeenAt).ToList();
    }

    public async Task<bool> RevokeAsync(string userId, string sessionId, CancellationToken cancellationToken = default)
    {
        var sessions = await store.ActiveAsync(userId, cancellationToken);

        // Only ids from the user's own list: a family id of another user must
        // not be revocable by guessing it.
        if (sessions.All(s => s.Id != sessionId)) return false;

        await jwt.RevokeFamilyAsync(sessionId, cancellationToken);
        await store.RemoveAsync(userId, [sessionId], cancellationToken);
        return true;
    }

    public Task<int> RevokeOthersAsync(string userId, string? keepSessionId, CancellationToken cancellationToken = default)
        => RevokeWhereAsync(userId, s => s.Id != keepSessionId, cancellationToken);

    public Task<int> RevokeAllAsync(string userId, CancellationToken cancellationToken = default)
        => RevokeWhereAsync(userId, _ => true, cancellationToken);

    private async Task<int> RevokeWhereAsync(string userId, Func<UserSession, bool> match, CancellationToken cancellationToken)
    {
        var targets = (await store.ActiveAsync(userId, cancellationToken)).Where(match).Select(s => s.Id).ToList();

        foreach (var id in targets)
            await jwt.RevokeFamilyAsync(id, cancellationToken);

        await store.RemoveAsync(userId, targets, cancellationToken);
        return targets.Count;
    }
}
