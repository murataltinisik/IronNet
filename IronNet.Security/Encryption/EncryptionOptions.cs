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

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Key, "Key")
        .When(!string.IsNullOrWhiteSpace(Key) && Key.Length < 16, "Key: is too short; use 32 random bytes in base64.");
}
