using IronNet.Core.Options;
namespace IronNet.Security.Encryption;

/// <summary>Bound from "IronNet:Services:Encryption".</summary>
public class EncryptionOptions : IValidatedOptions
{
    /// <summary>
    /// The current key. Either 32 random bytes in Base64 (recommended,
    /// e.g. <c>openssl rand -base64 32</c>) or any passphrase, from which a key
    /// is derived. Everything new is encrypted with this key.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Earlier keys, still accepted for decryption. Key rotation: move the old
    /// value from Key to here, set a new Key, re-encrypt stored values at your
    /// own pace (decrypt + encrypt), then remove the old key.
    /// </summary>
    public string[] PreviousKeys { get; set; } = [];

    /// <summary>
    /// Key of the blind indexes (IBlindIndexer). It must never change once
    /// indexes are stored, so it is kept apart from <see cref="Key"/>, which
    /// rotates. Empty: derived from Key (then do not rotate Key while indexes exist).
    /// </summary>
    public string BlindIndexKey { get; set; } = string.Empty;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Key, "Key")
        .When(!string.IsNullOrWhiteSpace(Key) && Key.Length < 16, "Key: is too short; use 32 random bytes in base64.");
}
