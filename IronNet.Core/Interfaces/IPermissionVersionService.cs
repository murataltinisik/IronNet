namespace IronNet.Core.Interfaces;

/// <summary>
/// Makes role and permission changes take effect immediately instead of when
/// the access token expires. Put <see cref="GetVersionAsync"/>'s value into the
/// token as the "pv" claim when issuing it; PermissionVersionBehavior rejects
/// (401) a token whose "pv" is no longer current, and the client gets a new
/// token with the new permissions through its refresh token.
/// </summary>
public interface IPermissionVersionService
{
    /// <summary>The value to store in the token's "pv" claim, e.g. "3.12".</summary>
    Task<string> GetVersionAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Call after changing one user's roles or permissions.</summary>
    Task InvalidateUserAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Call after changing what a role may do: every user's token must be renewed.</summary>
    Task InvalidateAllAsync(CancellationToken cancellationToken = default);
}
