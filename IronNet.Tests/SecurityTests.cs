using System.Security.Cryptography;
using System.Text;
using IronNet.Security.Encryption;
using IronNet.Security.Hashing;
using IronNet.Security.Totp;
using Konscious.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class EncryptionTests
{
    private static EncryptionService Create(string key, params string[] previous)
        => new(Options.Create(new EncryptionOptions { Key = key, PreviousKeys = previous }));

    [Fact]
    public void Round_trips_with_the_v2_format()
    {
        var service = Create("passphrase");
        string cipher = service.Encrypt("gizli değer");

        Assert.StartsWith("v2:", cipher);
        Assert.Equal("gizli değer", service.Decrypt(cipher));
    }

    [Fact]
    public void Tampering_is_detected()
    {
        var service = Create("passphrase");
        byte[] data = Convert.FromBase64String(service.Encrypt("value")[3..]);
        data[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt("v2:" + Convert.ToBase64String(data)));
    }

    [Fact]
    public void Rotated_keys_still_decrypt()
    {
        string cipher = Create("old-key").Encrypt("value");
        Assert.Equal("value", Create("new-key", "old-key").Decrypt(cipher));
    }

    [Fact]
    public void Legacy_cbc_values_still_decrypt()
    {
        // The format written by IronNet 1.0: Base64(IV | AES-CBC(SHA256(key))).
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes("legacy"));
        aes.GenerateIV();
        byte[] plain = Encoding.UTF8.GetBytes("old data");
        byte[] cipher = aes.CreateEncryptor().TransformFinalBlock(plain, 0, plain.Length);
        string legacy = Convert.ToBase64String([.. aes.IV, .. cipher]);

        Assert.Equal("old data", Create("legacy").Decrypt(legacy));
    }
}

public class HashTests
{
    private static readonly HashService Fast = new(Options.Create(new HashingOptions { MemorySizeKb = 1024, Iterations = 1, DegreeOfParallelism = 1 }));

    [Fact]
    public void Hash_verifies_and_uses_phc_format()
    {
        string hash = Fast.Hash("P@ss<word>;");
        Assert.StartsWith("$argon2id$v=19$m=1024,t=1,p=1$", hash);
        Assert.True(Fast.Verify("P@ss<word>;", hash));
        Assert.False(Fast.Verify("wrong", hash));
    }

    [Fact]
    public void Legacy_hashes_verify_and_need_rehash()
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        using var argon = new Argon2id(Encoding.UTF8.GetBytes("secret")) { Salt = salt, DegreeOfParallelism = 8, MemorySize = 65536, Iterations = 4 };
        string legacy = Convert.ToBase64String([.. salt, .. argon.GetBytes(32)]);

        Assert.True(Fast.Verify("secret", legacy));
        Assert.True(Fast.NeedsRehash(legacy));
        Assert.False(Fast.NeedsRehash(Fast.Hash("secret")));
    }

    [Fact]
    public void Malformed_hash_returns_false()
        => Assert.False(Fast.Verify("x", "not a hash"));
}

public class TotpTests
{
    private readonly TotpService _totp = new();

    [Fact]
    public void Matches_rfc_6238_test_vector()
    {
        // RFC 6238 appendix B, SHA1, T = 59 s: 94287082 → last 6 digits.
        string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // "12345678901234567890"
        Assert.Equal("287082", _totp.GenerateCode(secret, DateTimeOffset.FromUnixTimeSeconds(59)));
    }

    [Fact]
    public void Verifies_with_drift_window()
    {
        string secret = _totp.GenerateSecret();
        var now = DateTimeOffset.UtcNow;
        string previous = _totp.GenerateCode(secret, now.AddSeconds(-30));

        Assert.True(_totp.Verify(secret, previous, 1, now));
        Assert.False(_totp.Verify(secret, previous, 0, now));
        Assert.False(_totp.Verify(secret, "12a456", 1, now));
    }
}
