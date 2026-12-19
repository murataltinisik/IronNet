namespace IronNet.Core.Caching;

/// <summary>
/// Cache keys shared between the framework and the application. Partial so an
/// application can add its own keys to the same class.
/// </summary>
public static partial class CacheKeys
{
    /// <summary>
    /// The signed-in user's status entry (UserStatusCacheEntry). Namespaced in
    /// lower case: [CacheRemove("Users", true)] clears every key starting with
    /// "Users", and the old "Users:{id}" form was caught by it, which signed
    /// every user out whenever any user was created, updated or deleted.
    /// </summary>
    public static string User(Guid userId) => $"ironnet:user-status:{userId}";

    /// <summary>
    /// Key of a stored refresh token. JwtService passes the SHA-256 hash of the
    /// token here, never the token itself, so a Redis dump does not hand out
    /// usable refresh tokens.
    /// </summary>
    public static string TokenKey(string refreshTokenHash) => $"RefreshToken:{refreshTokenHash}";

    public static string TokenFamilyKey(string familyId) => $"RefreshTokenFamily:{familyId}";

    /// <summary>Set once a family is revoked; any token of that family is rejected afterwards.</summary>
    public static string TokenFamilyRevokedKey(string familyId) => $"RefreshTokenFamily:{familyId}:revoked";

    /// <summary>Single-use marker written atomically when a refresh token is rotated.</summary>
    public static string TokenUsedKey(string refreshTokenHash) => $"RefreshToken:{refreshTokenHash}:used";

    /// <summary>The user's signed-in devices (list of UserSession).</summary>
    /// <remarks>Namespaced for the same reason as <see cref="User"/>: a "UserSessions" cache group must not clear it.</remarks>
    public static string UserSessions(string userId) => $"ironnet:user-sessions:{userId}";

    public static string MaintenanceStatus => "Maintenance:status";
}
