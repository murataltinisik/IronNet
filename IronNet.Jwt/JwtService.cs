using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Caching;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Jwt;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace IronNet.Jwt;

public class JwtService : IJwtService
{
    private readonly JwtOptions _options;
    private readonly SymmetricSecurityKey _signingKey;
    private readonly ICacheService _cacheService;

    public JwtService(IOptions<JwtOptions> options, ICacheService cacheService)
    {
        _options = options.Value;
        _cacheService = cacheService;

        if (string.IsNullOrWhiteSpace(_options.Secret))
            throw new InvalidOperationException("JWT secret is not configured.");

        _signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Secret));
    }

    public string GenerateToken(IEnumerable<Claim> claims)
    {
        var credentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_options.ExpirationInMinutes),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        byte[] randomBytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(randomBytes);
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        var handler = new JwtSecurityTokenHandler();

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = _options.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = _signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        try
        {
            var principal = handler.ValidateToken(token, validationParameters, out _);
            return principal;
        }
        catch
        {
            return null;
        }
    }

    public async Task StoreRefreshTokenAsync(string refreshToken, string userId, string familyId, CancellationToken cancellationToken = default)
    {
        // The family id comes from the caller so it matches the access token's "fid" claim.
        var entry = new RefreshTokenEntry { UserId = userId, FamilyId = familyId, IsUsed = false };
        // Refresh tokens live for the configured number of days.
        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        // Store the token entry.
        await _cacheService.SetAsync(CacheKeys.TokenKey(refreshToken), entry, expiration, cancellationToken);
        // Add the token to its family so the family can be revoked as a whole.
        await AddToFamilyAsync(familyId, refreshToken, expiration, cancellationToken);
    }

    public async Task<(string UserId, string FamilyId, string NewRefreshToken)> RotateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        // Look up the incoming token.
        var entry = await _cacheService.GetAsync<RefreshTokenEntry>(CacheKeys.TokenKey(refreshToken), cancellationToken);

        // Unknown, expired or revoked token.
        if (entry is null)
            throw new RefreshTokenReuseException("Invalid refresh token.");

        if (entry.IsUsed)
        {
            // Reuse detected: the token was already rotated, so revoke the whole family.
            await RevokeFamilyAsync(entry.FamilyId, cancellationToken);
            throw new RefreshTokenReuseException("Refresh token reuse detected. All sessions have been revoked.");
        }

        // Refresh tokens live for the configured number of days.
        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        // Mark the old token as used; it is kept so a later reuse can be detected.
        entry.IsUsed = true;
        await _cacheService.SetAsync(CacheKeys.TokenKey(refreshToken), entry, expiration, cancellationToken);

        // Issue the next token in the same family.
        string newRefreshToken = GenerateRefreshToken();
        var newEntry = new RefreshTokenEntry { UserId = entry.UserId, FamilyId = entry.FamilyId, IsUsed = false };

        // Store the new token and add it to the family.
        await _cacheService.SetAsync(CacheKeys.TokenKey(newRefreshToken), newEntry, expiration, cancellationToken);
        await AddToFamilyAsync(entry.FamilyId, newRefreshToken, expiration, cancellationToken);

        // The family id is returned so the new access token keeps the same "fid" claim.
        return (entry.UserId, entry.FamilyId, newRefreshToken);
    }

    public async Task RevokeFamilyAsync(string familyId, CancellationToken cancellationToken = default)
    {
        // Key of the family's token list.
        string familyKey = CacheKeys.TokenFamilyKey(familyId);
        // All tokens issued in this family.
        var tokens = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? new List<string>();

        // Delete every token in the family.
        foreach (var token in tokens)
            await _cacheService.RemoveAsync(CacheKeys.TokenKey(token), cancellationToken);

        // Delete the family itself.
        await _cacheService.RemoveAsync(familyKey, cancellationToken);
    }
    
    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        await _cacheService.RemoveAsync(CacheKeys.TokenKey(refreshToken), cancellationToken);
    }

    private async Task AddToFamilyAsync(string familyId, string refreshToken, TimeSpan expiration, CancellationToken cancellationToken)
    {
        string familyKey = CacheKeys.TokenFamilyKey(familyId);
        var tokens = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? new List<string>();
        tokens.Add(refreshToken);
        await _cacheService.SetAsync(familyKey, tokens, expiration, cancellationToken);
    }
}