using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace IronNet.Security.Encryption;

/// <summary>
/// Symmetric encryption for values stored at rest (API secrets, TOTP
/// secrets, connection strings…).
/// <para>
/// Format "v2:" + Base64(nonce[12] | tag[16] | ciphertext) using AES-256-GCM.
/// GCM authenticates the data: a modified or truncated ciphertext fails to
/// decrypt instead of producing attacker-controlled plaintext (the old
/// AES-CBC format without a MAC allowed padding-oracle and bit-flipping
/// attacks).
/// </para>
/// <para>
/// Values written by earlier versions (no prefix, AES-CBC) are still
/// decrypted, so existing data keeps working; they are rewritten in the new
/// format the next time the application encrypts them.
/// </para>
/// </summary>
public class EncryptionService : IEncryptionService
{
    private const string VersionPrefix = "v2:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[][] _gcmKeys;
    private readonly byte[][] _legacyKeys;

    public EncryptionService(IOptions<EncryptionOptions> options)
    {
        if (string.IsNullOrWhiteSpace(options.Value.Key))
            throw new InvalidOperationException("Encryption key is not configured.");

        string[] keys = [options.Value.Key, .. options.Value.PreviousKeys.Where(k => !string.IsNullOrWhiteSpace(k))];

        _gcmKeys = keys.Select(DeriveKey).ToArray();
        // The legacy format used SHA-256 of the configured string as the AES key.
        _legacyKeys = keys.Select(k => SHA256.HashData(Encoding.UTF8.GetBytes(k))).ToArray();
    }

    public string Encrypt(string plainText)
    {
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] output = new byte[NonceSize + TagSize + plainBytes.Length];

        Span<byte> nonce = output.AsSpan(0, NonceSize);
        Span<byte> tag = output.AsSpan(NonceSize, TagSize);
        Span<byte> cipher = output.AsSpan(NonceSize + TagSize);

        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_gcmKeys[0], TagSize);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        return VersionPrefix + Convert.ToBase64String(output);
    }

    public string Decrypt(string cipherText)
    {
        if (cipherText.StartsWith(VersionPrefix, StringComparison.Ordinal))
            return DecryptGcm(Convert.FromBase64String(cipherText[VersionPrefix.Length..]));

        return DecryptLegacy(Convert.FromBase64String(cipherText));
    }

    private string DecryptGcm(byte[] data)
    {
        if (data.Length < NonceSize + TagSize)
            throw new CryptographicException("The encrypted value is too short.");

        ReadOnlySpan<byte> nonce = data.AsSpan(0, NonceSize);
        ReadOnlySpan<byte> tag = data.AsSpan(NonceSize, TagSize);
        ReadOnlySpan<byte> cipher = data.AsSpan(NonceSize + TagSize);
        byte[] plain = new byte[cipher.Length];

        // Current key first, then the rotated-out ones. A wrong key fails the
        // tag check, so trying them in turn cannot yield wrong plaintext.
        foreach (byte[] key in _gcmKeys)
        {
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            catch (AuthenticationTagMismatchException)
            {
            }
        }

        throw new CryptographicException("The value could not be decrypted with any configured key, or it was tampered with.");
    }

    private string DecryptLegacy(byte[] fullBytes)
    {
        foreach (byte[] key in _legacyKeys)
        {
            try
            {
                using var aes = Aes.Create();
                aes.Key = key;

                byte[] iv = fullBytes[..(aes.BlockSize / 8)];
                byte[] cipherBytes = fullBytes[iv.Length..];
                aes.IV = iv;

                using var decryptor = aes.CreateDecryptor();
                return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length));
            }
            catch (CryptographicException)
            {
            }
        }

        throw new CryptographicException("The value could not be decrypted with any configured key.");
    }

    /// <summary>
    /// A Base64 string of exactly 32 bytes is used as-is. Anything else is a
    /// passphrase: HKDF turns it into a 256-bit key, with a fixed context so
    /// the same passphrase never yields the legacy CBC key.
    /// </summary>
    private static byte[] DeriveKey(string configured)
    {
        try
        {
            byte[] raw = Convert.FromBase64String(configured);
            if (raw.Length == 32) return raw;
        }
        catch (FormatException)
        {
        }

        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(configured), 32,
            salt: [], info: "IronNet.Encryption.v2"u8.ToArray());
    }
}
