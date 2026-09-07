using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace IronNet.Security.Encryption;

/// <summary>
/// Provides AES-CBC based symmetric encryption and decryption for
/// protecting sensitive string data. The encryption key is derived
/// from configuration supplied by the consuming application, and a
/// fresh random IV is generated for every encryption operation.
/// </summary>
public class EncryptionService : IEncryptionService
{
    // The derived 256-bit AES key, computed once at construction time
    // and reused for every Encrypt/Decrypt call on this instance.
    private readonly byte[] _key;

    public EncryptionService(IOptions<EncryptionOptions> options)
    {
        if (string.IsNullOrWhiteSpace(options.Value.Key))
            throw new InvalidOperationException("Encryption key is not configured.");

        // Derive a fixed 256-bit key via SHA-256, so the consumer can supply
        // a key of any length without worrying about AES's exact size requirement.
        _key = SHA256.HashData(Encoding.UTF8.GetBytes(options.Value.Key));
    }

    /// <summary>
    /// Encrypts the given plain text using AES-CBC with a randomly
    /// generated IV, returning a Base64 string containing the IV
    /// followed by the ciphertext.
    /// </summary>
    public string Encrypt(string plainText)
    {
        using var aes = Aes.Create();
        aes.Key = _key;

        // A new random IV must be generated for every encryption call.
        // Reusing an IV across multiple encryptions of the same key
        // would leak information about the plaintext in CBC mode.
        aes.GenerateIV();

        using var encryptor = aes.CreateEncryptor();
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

        // Prepend the IV to the ciphertext so Decrypt can retrieve it later.
        // The IV itself is not secret, it just needs to travel alongside
        // the ciphertext so the exact same value is used to decrypt it.
        byte[] result = new byte[aes.IV.Length + cipherBytes.Length];
        Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
        Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);

        // Base64-encode the combined IV + ciphertext so the result is a
        // safe, storable/transmittable string (e.g. for database columns, JSON, etc.).
        return Convert.ToBase64String(result);
    }

    /// <summary>
    /// Decrypts a Base64 string previously produced by <see cref="Encrypt"/>,
    /// extracting the prepended IV before decrypting the remaining ciphertext.
    /// </summary>
    public string Decrypt(string cipherText)
    {
        byte[] fullBytes = Convert.FromBase64String(cipherText);

        using var aes = Aes.Create();
        aes.Key = _key;

        // The IV was prepended during encryption using a fixed length
        // equal to the AES block size (16 bytes for a 128-bit block size).
        byte[] iv = new byte[aes.BlockSize / 8];
        byte[] cipherBytes = new byte[fullBytes.Length - iv.Length];

        // Split the combined buffer back into its IV and ciphertext components.
        Buffer.BlockCopy(fullBytes, 0, iv, 0, iv.Length);
        Buffer.BlockCopy(fullBytes, iv.Length, cipherBytes, 0, cipherBytes.Length);

        aes.IV = iv;

        using var decryptor = aes.CreateDecryptor();
        byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);

        return Encoding.UTF8.GetString(plainBytes);
    }
}