using System.Security.Cryptography;
using IronNet.Core.Interfaces;

namespace IronNet.Utilities.RandomString;

/// <summary>
/// Provides cryptographically secure random string generation utilities.
/// </summary>
public class RandomStringService : IRandomStringService
{
    private const string Digits = "0123456789";
    private const string LowerCase = "abcdefghijklmnopqrstuvwxyz";
    private const string UpperCase = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Special = "!@#$%^&*()-_=+[]{}";

    /// <summary>
    /// Generates a cryptographically secure random numeric code of the specified length.
    /// Suitable for OTP and verification codes sent via email or SMS.
    /// </summary>
    /// <param name="length">The number of digits in the generated code. Defaults to 6.</param>
    public string GenerateNumeric(int length = 6)
        => Generate(length, Digits);

    /// <summary>
    /// Generates a cryptographically secure random alphanumeric string of the specified length.
    /// Suitable for tokens, slugs, or short-lived identifiers.
    /// </summary>
    /// <param name="length">The number of characters in the generated string. Defaults to 32.</param>
    public string GenerateAlphanumeric(int length = 32)
        => Generate(length, LowerCase + UpperCase + Digits);

    /// <summary>
    /// Generates a cryptographically secure random string using only lowercase letters and digits.
    /// Suitable for URL-safe tokens and public identifiers.
    /// </summary>
    /// <param name="length">The number of characters in the generated string. Defaults to 32.</param>
    public string GenerateUrlSafe(int length = 32)
        => Generate(length, LowerCase + Digits);

    /// <summary>
    /// Generates a cryptographically secure random password containing uppercase,
    /// lowercase, digits, and special characters.
    /// </summary>
    /// <param name="length">The number of characters in the generated password. Defaults to 16.</param>
    public string GeneratePassword(int length = 16)
        => Generate(length, LowerCase + UpperCase + Digits + Special);

    /// <summary>
    /// Core generation method. Uses <see cref="RandomNumberGenerator"/> to avoid modulo bias
    /// by rejecting bytes that fall outside the largest multiple of the alphabet size.
    /// </summary>
    /// <param name="length">Number of characters to generate.</param>
    /// <param name="alphabet">The set of characters to draw from.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when length is less than 1.</exception>
    /// <exception cref="ArgumentException">Thrown when alphabet is null or empty.</exception>
    private string Generate(int length, string alphabet)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentException.ThrowIfNullOrEmpty(alphabet);

        // Largest multiple of alphabet length that fits in a byte (0–255)
        // to eliminate modulo bias when sampling random bytes.
        var maxValidByte = 256 - (256 % alphabet.Length);

        var result = new char[length];
        var buffer = new byte[length * 2]; // Over-allocate to reduce refill rounds
        var filled = 0;

        while (filled < length)
        {
            RandomNumberGenerator.Fill(buffer);

            foreach (var b in buffer)
            {
                // Discard bytes outside the unbiased range
                if (b >= maxValidByte) continue;

                result[filled++] = alphabet[b % alphabet.Length];

                if (filled == length) break;
            }
        }

        return new string(result);
    }
}