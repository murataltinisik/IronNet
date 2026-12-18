using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace IronNet.Security.Encryption;

/// <inheritdoc cref="IBlindIndexer"/>
public sealed class BlindIndexer : IBlindIndexer
{
    private readonly byte[] _key;

    public BlindIndexer(IOptions<EncryptionOptions> options)
    {
        string source = string.IsNullOrWhiteSpace(options.Value.BlindIndexKey) ? options.Value.Key : options.Value.BlindIndexKey;
        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidOperationException("IronNet:Services:Encryption:Key (or BlindIndexKey) is required for blind indexes.");

        // A purpose-specific key: the same secret never doubles as an AES key.
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(source), 32,
            salt: [], info: "IronNet.BlindIndex.v1"u8.ToArray());
    }

    public string Compute(string value, bool caseSensitive = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        string normalized = caseSensitive ? value.Trim() : value.Trim().ToUpperInvariant();
        byte[] hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(normalized.Normalize(NormalizationForm.FormC)));
        // 32 hex characters (128 bits): plenty against collisions, short enough for an index.
        return Convert.ToHexString(hash, 0, 16).ToLower(CultureInfo.InvariantCulture);
    }
}
