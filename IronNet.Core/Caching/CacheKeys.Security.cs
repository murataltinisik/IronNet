namespace IronNet.Core.Caching;

public static partial class CacheKeys
{
    /// <summary>The user's permission version; bumped whenever the user's roles or permissions change.</summary>
    public static string PermissionVersion(string userId) => $"PermissionVersion:{userId}";

    /// <summary>The global permission version; bumped when a role's permissions change (affects many users).</summary>
    public static string PermissionVersionGlobal => "PermissionVersion:global";

    /// <summary>Marks a TOTP time step as used by a user, so the same code cannot be replayed.</summary>
    public static string TwoFactorUsedStep(string userId, long timeStep) => $"TwoFactor:{userId}:used:{timeStep}";
}
