namespace IronNet.Core.Interfaces;

/// <summary>
/// Provides access to the identity and claims of the user making the
/// current request, resolved from the authenticated context (e.g. a
/// validated JWT). Implementations depend on the current HTTP context,
/// making this service only usable within a web request pipeline.
/// </summary>
public interface ICurrentUserService
{
    /// <summary>
    /// Gets the refresh token family id of the current login, read from the
    /// access token's "fid" claim, or <c>null</c> if there is no authenticated
    /// user or the token was issued without this claim. Used on logout to
    /// revoke every refresh token issued for this login.
    /// </summary>
    string? FamilyId { get; }
    
    /// <summary>
    /// Gets a value indicating whether the current request has an
    /// authenticated user.
    /// </summary>
    bool IsAuthenticated { get; }

    /// <summary>
    /// Gets the identifier of the authenticated user, or <c>null</c>
    /// if there is no authenticated user for the current request.
    /// </summary>
    string? UserId { get; }

    /// <summary>
    /// Determines whether the current user belongs to the given role.
    /// </summary>
    bool IsInRole(string role);

    /// <summary>
    /// Determines whether the current user holds the given permission,
    /// checked against "permission" type claims.
    /// </summary>
    bool HasPermission(string permission);

    /// <summary>
    /// Gets all roles assigned to the current user, resolved from the
    /// authenticated token's role claims. Returns an empty collection
    /// if there is no authenticated user, or the user holds no roles.
    /// </summary>
    IReadOnlyCollection<string> Roles { get; }

    /// <summary>
    /// Gets all permissions assigned to the current user, resolved from
    /// the authenticated token's "permission" type claims. Returns an
    /// empty collection if there is no authenticated user, or the user
    /// holds no permissions.
    /// </summary>
    IReadOnlyCollection<string> Permissions { get; }

    /// <summary>
    /// The first value of a claim of the current user (e.g. "pv"), or null.
    /// Default implementation returns null so existing implementations still compile.
    /// </summary>
    string? GetClaim(string claimType) => null;

    /// <summary>
    /// True when the current token says the user passed a second factor
    /// ("amr" claim containing "mfa"). Default false.
    /// </summary>
    bool IsTwoFactorAuthenticated => false;

    /// <summary>The admin acting as this user, when the token is an impersonation token.</summary>
    string? ImpersonatorId => GetClaim(IronNet.Core.Impersonation.ImpersonationClaims.Actor);

    bool IsImpersonated => ImpersonatorId is not null;
}
