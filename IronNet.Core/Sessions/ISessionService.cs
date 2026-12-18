namespace IronNet.Core.Sessions;

/// <summary>
/// "Where am I signed in?": lists a user's sessions and signs devices out.
/// Sessions are recorded by the JWT service when refresh tokens are stored and rotated.
/// </summary>
public interface ISessionService
{
    /// <summary>Active sessions, most recently used first; <see cref="UserSession.IsCurrent"/> marks the caller's.</summary>
    Task<IReadOnlyList<UserSession>> ListAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Signs one device out. Returns <c>false</c> when the session does not belong to the user.</summary>
    Task<bool> RevokeAsync(string userId, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Signs out every device except <paramref name="keepSessionId"/> (usually the current one). Returns how many were revoked.</summary>
    Task<int> RevokeOthersAsync(string userId, string? keepSessionId, CancellationToken cancellationToken = default);

    /// <summary>Signs out every device, e.g. after a password change.</summary>
    Task<int> RevokeAllAsync(string userId, CancellationToken cancellationToken = default);
}
