using System.Security.Claims;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for generating and validating JWT access tokens.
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
}