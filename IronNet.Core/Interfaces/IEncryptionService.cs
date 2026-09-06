namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines symmetric encryption and decryption operations for protecting
/// sensitive string data (e.g. before persisting to a database).
/// </summary>
public interface IEncryptionService
{
    /// <summary>
    /// Encrypts the given plain text value, returning a base64-encoded
    /// ciphertext that can be safely stored or transmitted as a string.
    /// </summary>
    string Encrypt(string value);

    /// <summary>
    /// Decrypts a base64-encoded ciphertext previously produced by
    /// <see cref="Encrypt"/>, returning the original plain text value.
    /// </summary>
    string Decrypt(string value);
}