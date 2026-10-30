namespace IronNet.Core.Interfaces;

public interface IRandomStringService
{
    /// <summary>
    /// Generates a cryptographically secure random numeric code of the specified length.
    /// Suitable for OTP and verification codes sent via email or SMS.
    /// </summary>
    string GenerateNumeric(int length = 6);

    /// <summary>
    /// Generates a cryptographically secure random alphanumeric string of the specified length.
    /// Suitable for tokens, slugs, or short-lived identifiers.
    /// </summary>
    string GenerateAlphanumeric(int length = 32);

    /// <summary>
    /// Generates a cryptographically secure random string using only lowercase letters and digits.
    /// Suitable for URL-safe tokens and public identifiers.
    /// </summary>
    string GenerateUrlSafe(int length = 32);

    /// <summary>
    /// Generates a cryptographically secure random password containing uppercase,
    /// lowercase, digits, and special characters.
    /// </summary>
    string GeneratePassword(int length = 16);
}