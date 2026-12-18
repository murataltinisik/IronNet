namespace IronNet.Core.Interfaces;

/// <summary>
/// Time-based one-time passwords (RFC 6238), the codes shown by Google
/// Authenticator, Microsoft Authenticator, 1Password and similar apps.
/// Used to build two-factor authentication:
/// <list type="number">
/// <item>Enable: <see cref="GenerateSecret"/>, store it encrypted on the user, show
/// <see cref="GetProvisioningUri"/> as a QR code.</item>
/// <item>Confirm and log in: <see cref="Verify"/> the 6-digit code the user types.</item>
/// </list>
/// </summary>
public interface ITotpService
{
    /// <summary>Creates a new random shared secret, Base32 encoded (what authenticator apps expect).</summary>
    /// <param name="byteLength">Secret size in bytes; 20 (160 bits) is the RFC recommendation.</param>
    string GenerateSecret(int byteLength = 20);

    /// <summary>The code valid right now (or at <paramref name="timestamp"/>) for the given secret.</summary>
    string GenerateCode(string base32Secret, DateTimeOffset? timestamp = null);

    /// <summary>
    /// Checks a code typed by the user, accepting <paramref name="allowedDriftSteps"/>
    /// 30-second steps before and after now to tolerate clock drift. Comparison is
    /// constant-time. Callers should also remember the last accepted step per user
    /// to stop the same code being used twice.
    /// </summary>
    bool Verify(string base32Secret, string code, int allowedDriftSteps = 1, DateTimeOffset? timestamp = null);

    /// <summary>
    /// The otpauth:// URI to render as a QR code, e.g.
    /// otpauth://totp/MyApp:ali%40example.com?secret=...&amp;issuer=MyApp
    /// </summary>
    string GetProvisioningUri(string issuer, string accountName, string base32Secret);
}
