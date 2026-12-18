using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Caching;
using IronNet.Core.Interfaces;

namespace IronNet.Security.TwoFactor;

/// <inheritdoc cref="ITwoFactorService"/>
public sealed class TwoFactorService : ITwoFactorService
{
    private const int StepSeconds = 30;
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I

    private readonly ITotpService _totp;
    private readonly IEncryptionService _encryption;
    private readonly ICacheService? _cache;
    private readonly TimeProvider _time;

    public TwoFactorService(ITotpService totp, IEncryptionService encryption, IServiceProvider services)
        : this(totp, encryption, services.GetService(typeof(ICacheService)) as ICacheService, TimeProvider.System) { }

    public TwoFactorService(ITotpService totp, IEncryptionService encryption, ICacheService? cache, TimeProvider time)
    {
        _totp = totp;
        _encryption = encryption;
        _cache = cache;
        _time = time;
    }

    public TwoFactorSetup BeginSetup(string issuer, string accountName)
    {
        string secret = _totp.GenerateSecret();
        return new TwoFactorSetup(secret, _totp.GetProvisioningUri(issuer, accountName, secret));
    }

    public async Task<bool> VerifyCodeAsync(string userId, string secret, string code, CancellationToken cancellationToken = default)
    {
        code = code.Replace(" ", string.Empty);
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return false;

        DateTimeOffset now = _time.GetUtcNow();
        byte[] given = Encoding.ASCII.GetBytes(code);

        // One step of clock drift either way, as authenticator apps expect.
        foreach (int offset in new[] { 0, -1, 1 })
        {
            DateTimeOffset at = now.AddSeconds(offset * StepSeconds);
            byte[] expected = Encoding.ASCII.GetBytes(_totp.GenerateCode(secret, at));
            if (!CryptographicOperations.FixedTimeEquals(given, expected)) continue;

            if (_cache is null)
                throw new InvalidOperationException("ITwoFactorService needs an ICacheService to block reused codes.");

            long step = at.ToUnixTimeSeconds() / StepSeconds;
            // Atomic: of two requests with the same code only one gets true.
            return await _cache.SetIfNotExistsAsync(CacheKeys.TwoFactorUsedStep(userId, step), true, TimeSpan.FromSeconds(StepSeconds * 3), cancellationToken);
        }

        return false;
    }

    public RecoveryCodeSet GenerateRecoveryCodes(int count = 10)
    {
        var codes = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            Span<char> chars = stackalloc char[8];
            for (int j = 0; j < chars.Length; j++)
                chars[j] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
            codes.Add($"{chars[..4]}-{chars[4..]}");
        }

        return new RecoveryCodeSet(codes, codes.Select(HashRecoveryCode).ToList());
    }

    public int VerifyRecoveryCode(string code, IReadOnlyList<string> hashes)
    {
        byte[] candidate = Convert.FromHexString(HashRecoveryCode(code));
        for (int i = 0; i < hashes.Count; i++)
        {
            if (hashes[i].Length == candidate.Length * 2
                && CryptographicOperations.FixedTimeEquals(candidate, Convert.FromHexString(hashes[i])))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// SHA-256 is enough here (unlike passwords): a code has 40 random bits
    /// and is accepted once, behind brute-force protection.
    /// </summary>
    private static string HashRecoveryCode(string code)
    {
        string normalized = new(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    private sealed record DeviceTicket(string U, string S, long E);

    public string IssueRememberDeviceToken(string userId, string securityStamp, TimeSpan lifetime)
    {
        long expires = _time.GetUtcNow().Add(lifetime).ToUnixTimeSeconds();
        // Encrypted with AES-GCM: the cookie can be neither read nor forged.
        return _encryption.Encrypt(JsonSerializer.Serialize(new DeviceTicket(userId, StampHash(securityStamp), expires)));
    }

    public bool IsDeviceRemembered(string? token, string userId, string securityStamp)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var ticket = JsonSerializer.Deserialize<DeviceTicket>(_encryption.Decrypt(token));
            return ticket is not null
                   && ticket.U == userId
                   && ticket.S == StampHash(securityStamp)
                   && ticket.E > _time.GetUtcNow().ToUnixTimeSeconds();
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return false;
        }
    }

    // The stamp itself never leaves the server, even encrypted.
    private static string StampHash(string stamp) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)))[..16];
}
