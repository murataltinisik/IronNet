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
    /// Persists the given refresh token, associating it with the specified
    /// user, so it can later be exchanged for a new access token. Expires
    /// automatically after the configured refresh token lifetime.
    /// </summary>
    Task StoreRefreshTokenAsync(string refreshToken, string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a refresh token and, if it exists and hasn't expired,
    /// returns the identifier of the user it was issued to. Returns
    /// <c>null</c> if the refresh token is invalid, expired, or has
    /// already been revoked.
    /// </summary>
    Task<string?> ValidateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes the given refresh token, immediately invalidating it so
    /// it can no longer be exchanged for a new access token. Typically
    /// called on logout, or after rotating to a new refresh token.
    /// </summary>
    Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);
}