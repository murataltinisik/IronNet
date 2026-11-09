namespace IronNet.Core.Caching;

/// <summary>
/// The user's status as cached in Redis at login time, checked on every
/// subsequent request without hitting the database.
/// </summary>
public class UserStatusCacheEntry
{
    /// <summary>
    /// Identifier of the user this session belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Login history record created for the login that started this session.
    /// </summary>
    public Guid LoginHistoryId { get; set; }

    /// <summary>
    /// Refresh token family of the current login, matching the access token's
    /// "fid" claim. Revoked on logout, remote logout, or when a new login
    /// replaces this session. <c>null</c> for sessions created before this field existed.
    /// </summary>
    public string? FamilyId { get; set; }

    /// <summary>
    /// Whether the account was active when the session was created or last refreshed.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Whether the account was locked when the session was created or last refreshed.
    /// </summary>
    public bool IsLocked { get; set; }
}