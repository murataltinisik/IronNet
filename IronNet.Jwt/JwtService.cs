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

/// <summary>
/// Access tokens (JWT, HMAC-SHA256) and rotating refresh tokens stored in
/// the cache.
/// <para>
/// Refresh token rules:
/// <list type="bullet">
/// <item>Only the SHA-256 hash of a refresh token is used as cache key; the
/// token itself is never stored.</item>
/// <item>Each token is single-use. "Used" is claimed with one atomic
/// SET NX, so two simultaneous refreshes with the same token cannot both
/// succeed: the loser is treated as token reuse.</item>
/// <item>Reuse revokes the whole family (every session token descended from
/// the same login). Revocation is a marker key checked on every rotation,
/// so even a token missing from the family list is rejected.</item>
/// </list>
/// </para>
/// </summary>
public class JwtService : IJwtService
{
    private const int MinimumSecretBytes = 32;

    private readonly JwtOptions _options;
    private readonly SymmetricSecurityKey _signingKey;
    private readonly ICacheService _cacheService;
    private readonly ILocalizationService? _localizationService;
    private readonly SessionStore? _sessions;

    public JwtService(IOptions<JwtOptions> options, ICacheService cacheService)
        : this(options, cacheService, null) { }

    public JwtService(IOptions<JwtOptions> options, ICacheService cacheService, ILocalizationService? localizationService)
        : this(options, cacheService, localizationService, null) { }

    public JwtService(IOptions<JwtOptions> options, ICacheService cacheService, ILocalizationService? localizationService, SessionStore? sessions)
    {
        _options = options.Value;
        _cacheService = cacheService;
        _localizationService = localizationService;
        _sessions = sessions;

        if (string.IsNullOrWhiteSpace(_options.Secret))
            throw new InvalidOperationException("JWT secret is not configured.");

        byte[] secret = Encoding.UTF8.GetBytes(_options.Secret);
        if (secret.Length < MinimumSecretBytes)
            throw new InvalidOperationException($"JWT secret must be at least {MinimumSecretBytes} bytes long for HMAC-SHA256.");

        _signingKey = new SymmetricSecurityKey(secret);
    }

    public string GenerateToken(IEnumerable<Claim> claims)
        => GenerateToken(claims, TimeSpan.FromMinutes(_options.ExpirationInMinutes));

    public string GenerateToken(IEnumerable<Claim> claims, TimeSpan lifetime)
    {
        var credentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>256 random bits, URL-safe Base64 (no '+', '/' or '='), safe in cookies, headers and URLs.</summary>
    public string GenerateRefreshToken()
    {
        return Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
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
            // Pinning the algorithm rejects tokens that try "alg: none" or a
            // different HMAC/RSA algorithm with the same key material.
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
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
        var entry = new RefreshTokenEntry { UserId = userId, FamilyId = familyId, IsUsed = false };
        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        await _cacheService.SetAsync(CacheKeys.TokenKey(Hash(refreshToken)), entry, expiration, cancellationToken);
        await AddToFamilyAsync(familyId, refreshToken, expiration, cancellationToken);
        if (_sessions is not null) await _sessions.TouchAsync(userId, familyId, cancellationToken);
    }

    public async Task<(string UserId, string FamilyId, string NewRefreshToken)> RotateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        string tokenHash = Hash(refreshToken);
        var entry = await FindEntryAsync(refreshToken, tokenHash, cancellationToken);

        if (entry is null)
            throw new RefreshTokenReuseException(Translate("Exceptions.RefreshToken.Invalid", "Invalid refresh token."));

        if (entry.IsUsed || await _cacheService.HasAsync(CacheKeys.TokenFamilyRevokedKey(entry.FamilyId), cancellationToken))
        {
            await RevokeFamilyAsync(entry.FamilyId, cancellationToken);
            throw new RefreshTokenReuseException(Translate("Exceptions.RefreshToken.Reused", "Refresh token reuse detected. All sessions have been revoked."));
        }

        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        // The atomic claim: of two concurrent rotations, only one gets true.
        bool claimed = await _cacheService.SetIfNotExistsAsync(CacheKeys.TokenUsedKey(tokenHash), true, expiration, cancellationToken);
        if (!claimed)
        {
            await RevokeFamilyAsync(entry.FamilyId, cancellationToken);
            throw new RefreshTokenReuseException(Translate("Exceptions.RefreshToken.Reused", "Refresh token reuse detected. All sessions have been revoked."));
        }

        entry.IsUsed = true;
        await _cacheService.SetAsync(CacheKeys.TokenKey(tokenHash), entry, expiration, cancellationToken);

        string newRefreshToken = GenerateRefreshToken();
        var newEntry = new RefreshTokenEntry { UserId = entry.UserId, FamilyId = entry.FamilyId, IsUsed = false };

        await _cacheService.SetAsync(CacheKeys.TokenKey(Hash(newRefreshToken)), newEntry, expiration, cancellationToken);
        await AddToFamilyAsync(entry.FamilyId, newRefreshToken, expiration, cancellationToken);
        if (_sessions is not null) await _sessions.TouchAsync(entry.UserId, entry.FamilyId, cancellationToken);

        return (entry.UserId, entry.FamilyId, newRefreshToken);
    }

    public async Task RevokeFamilyAsync(string familyId, CancellationToken cancellationToken = default)
    {
        var expiration = TimeSpan.FromDays(_options.RefreshTokenExpirationInDays);

        // Marker first: from this moment every token of the family is refused,
        // including one stored concurrently and missing from the list below.
        await _cacheService.SetAsync(CacheKeys.TokenFamilyRevokedKey(familyId), true, expiration, cancellationToken);

        string familyKey = CacheKeys.TokenFamilyKey(familyId);
        var tokenHashes = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? [];

        foreach (var item in tokenHashes)
        {
            // Lists written before tokens were hashed hold raw tokens: TokenKey(item)
            // is then the legacy key, and the hashed key may exist after a migration.
            await _cacheService.RemoveAsync(CacheKeys.TokenKey(item), cancellationToken);
            if (item.Length != 64)
                await _cacheService.RemoveAsync(CacheKeys.TokenKey(Hash(item)), cancellationToken);
        }

        await _cacheService.RemoveAsync(familyKey, cancellationToken);
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        await _cacheService.RemoveAsync(CacheKeys.TokenKey(Hash(refreshToken)), cancellationToken);
        await _cacheService.RemoveAsync(LegacyKey(refreshToken), cancellationToken);
    }

    /// <summary>
    /// Looks the token up by hash; falls back to the pre-hashing key so
    /// sessions created before the upgrade keep working until they rotate.
    /// </summary>
    private async Task<RefreshTokenEntry?> FindEntryAsync(string refreshToken, string tokenHash, CancellationToken cancellationToken)
    {
        var entry = await _cacheService.GetAsync<RefreshTokenEntry>(CacheKeys.TokenKey(tokenHash), cancellationToken);
        if (entry is not null) return entry;

        entry = await _cacheService.PullAsync<RefreshTokenEntry>(LegacyKey(refreshToken), cancellationToken);
        if (entry is not null)
        {
            await _cacheService.SetAsync(CacheKeys.TokenKey(tokenHash), entry,
                TimeSpan.FromDays(_options.RefreshTokenExpirationInDays), cancellationToken);
        }

        return entry;
    }

    /// <summary>
    /// The family list is read-modify-write and may lose an entry under a race;
    /// that is acceptable because revocation relies on the revoked-family marker,
    /// the list only speeds up cleaning old keys.
    /// </summary>
    private async Task AddToFamilyAsync(string familyId, string refreshToken, TimeSpan expiration, CancellationToken cancellationToken)
    {
        string familyKey = CacheKeys.TokenFamilyKey(familyId);
        var tokenHashes = await _cacheService.GetAsync<List<string>>(familyKey, cancellationToken) ?? [];
        tokenHashes.Add(Hash(refreshToken));
        await _cacheService.SetAsync(familyKey, tokenHashes, expiration, cancellationToken);
    }

    private static string LegacyKey(string refreshToken) => $"RefreshToken:{refreshToken}";

    private static string Hash(string refreshToken)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

    private string Translate(string key, string fallback)
    {
        string? text = _localizationService?.Translate(key);
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }
}
