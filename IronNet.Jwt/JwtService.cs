using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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

    public async Task StoreRefreshTokenAsync(string refreshToken, string userId, CancellationToken cancellationToken = default)
    {
        string familyId = Guid.NewGuid().ToString();

        var entry = new RefreshTokenEntry { UserId = userId, FamilyId = familyId, IsUsed = false };
        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        await _cacheService.SetAsync(TokenKey(refreshToken), entry, expiration, cancellationToken);
        await AddToFamilyAsync(familyId, refreshToken, expiration, cancellationToken);
    }

    public async Task<(string UserId, string NewRefreshToken)> RotateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var entry = await _cacheService.GetAsync<RefreshTokenEntry>(TokenKey(refreshToken), cancellationToken);

        if (entry is null)
        {
            throw new RefreshTokenReuseException("Invalid refresh token.");
        }

        if (entry.IsUsed)
        {
            // Reuse detected — this token was already rotated out once.
            // Revoke the entire family: every token descended from the
            // same login is now considered compromised.
            await RevokeFamilyAsync(entry.FamilyId, cancellationToken);
            throw new RefreshTokenReuseException("Refresh token reuse detected. All sessions have been revoked.");
        }

        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        // Mark this token as used (not deleted — kept so a future reuse
        // attempt can still be detected against it).
        entry.IsUsed = true;
        await _cacheService.SetAsync(TokenKey(refreshToken), entry, expiration, cancellationToken);

        // Issue the next token in the same family.
        string newRefreshToken = GenerateRefreshToken();
        var newEntry = new RefreshTokenEntry { UserId = entry.UserId, FamilyId = entry.FamilyId, IsUsed = false };

        await _cacheService.SetAsync(TokenKey(newRefreshToken), newEntry, expiration, cancellationToken);
        await AddToFamilyAsync(entry.FamilyId, newRefreshToken, expiration, cancellationToken);

        return (entry.UserId, newRefreshToken);
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        await _cacheService.RemoveAsync(TokenKey(refreshToken), cancellationToken);
    }

    private static string TokenKey(string refreshToken) => $"RefreshToken:{refreshToken}";

    private static string FamilyKey(string familyId) => $"RefreshTokenFamily:{familyId}";

    private async Task AddToFamilyAsync(string familyId, string refreshToken, TimeSpan expiration, CancellationToken cancellationToken)
    {
        string familyKey = FamilyKey(familyId);
        var tokens = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? new List<string>();
        tokens.Add(refreshToken);
        await _cacheService.SetAsync(familyKey, tokens, expiration, cancellationToken);
    }

    private async Task RevokeFamilyAsync(string familyId, CancellationToken cancellationToken)
    {
        string familyKey = FamilyKey(familyId);
        var tokens = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? new List<string>();

        foreach (var token in tokens)
        {
            await _cacheService.RemoveAsync(TokenKey(token), cancellationToken);
        }

        await _cacheService.RemoveAsync(familyKey, cancellationToken);
    }
}