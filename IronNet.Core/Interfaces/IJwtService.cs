using System.Security.Claims;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for generating and validating JWT access tokens,
/// and for managing refresh tokens used to obtain new access tokens
/// without requiring the user to log in again.
/// </summary>
public interface IJwtService
{
    /// <summary>
    /// Generates a signed JWT access token containing the given claims
    /// (e.g. user id, role), using the configured secret, issuer, and
    /// expiration settings.
    /// </summary>
    string GenerateToken(IEnumerable<Claim> claims);

    /// <summary>An access token with its own lifetime (impersonation, short-lived links). Older implementations use their default lifetime.</summary>
    string GenerateToken(IEnumerable<Claim> claims, TimeSpan lifetime) => GenerateToken(claims);

    /// <summary>
    /// Generates a cryptographically random refresh token.
    /// </summary>
    string GenerateRefreshToken();

    /// <summary>
    /// Validates the given token and, if valid, returns its claims principal.
    /// Returns <c>null</c> if the token is invalid or expired.
    /// </summary>
    ClaimsPrincipal? ValidateToken(string token);

    /// <summary>
    /// Persists the given refresh token for the specified user and adds it to
    /// the given family. The same family id must be placed in the access token's
    /// "fid" claim so the family can be revoked on logout. Expires automatically
    /// after the configured refresh token lifetime.
    /// </summary>
    Task StoreRefreshTokenAsync(string refreshToken, string userId, string familyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes the given refresh token, immediately invalidating it so
    /// it can no longer be exchanged for a new access token.
    /// </summary>
    Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes every refresh token in the given family and removes the family
    /// itself. Called on logout with the access token's "fid" claim, so only
    /// the current device's session is ended.
    /// </summary>
    Task RevokeFamilyAsync(string familyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and rotates a refresh token: if valid and unused, marks it
    /// used, issues a new token in the same family, and returns the user id,
    /// the family id and the new token. If the token was already used before,
    /// the entire family is revoked and
    /// <see cref="Exceptions.RefreshTokenReuseException"/> is thrown.
    /// </summary>
    Task<(string UserId, string FamilyId, string NewRefreshToken)> RotateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);
}