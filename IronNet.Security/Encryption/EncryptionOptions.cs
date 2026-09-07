namespace IronNet.Security.Encryption;

/// <summary>
/// Configuration options for <see cref="EncryptionService"/>, bound from
/// the consuming application's configuration (e.g. appsettings.json).
/// </summary>
public class EncryptionOptions
{
    /// <summary>
    /// The base64-encoded 256-bit (32-byte) key used for AES encryption.
    /// Must be kept secret and consistent across encrypt/decrypt operations.
    /// </summary>
    public string Key { get; set; } = string.Empty;
}