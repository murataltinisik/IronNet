namespace IronNet.Core.Interfaces;

/// <summary>Data for the authenticator app setup screen.</summary>
/// <param name="Secret">Base32 secret; store it encrypted (IEncryptionService) and only after the user confirmed a first code.</param>
/// <param name="ProvisioningUri">otpauth:// URI to show as a QR code.</param>
public sealed record TwoFactorSetup(string Secret, string ProvisioningUri);

/// <summary>One-time recovery codes: show <see cref="Codes"/> once, store only <see cref="Hashes"/>.</summary>
public sealed record RecoveryCodeSet(IReadOnlyList<string> Codes, IReadOnlyList<string> Hashes);

/// <summary>
/// The building blocks of a two-factor login (IronNet.Security). The
/// application keeps the user's encrypted secret, recovery code hashes and a
/// security stamp; this service does the cryptography and the replay checks.
/// <para>
/// Typical flow: password OK → if 2FA is on, return "two factor required"
/// (or skip it for a trusted device) → user sends a code →
/// <see cref="VerifyCodeAsync"/> or <see cref="VerifyRecoveryCode"/> → issue
/// the token with the "amr": "mfa" claim (and optionally a remember-device token).
/// Protect the code endpoint with [IBruteForceProtectedRequest]: six digits
/// can otherwise be guessed.
/// </para>
/// </summary>
public interface ITwoFactorService
{
    TwoFactorSetup BeginSetup(string issuer, string accountName);

    /// <summary>
    /// Checks an authenticator code and records its time step, so the same
    /// code is accepted only once (a code seen over someone's shoulder cannot
    /// be reused). Requires ICacheService.
    /// </summary>
    Task<bool> VerifyCodeAsync(string userId, string secret, string code, CancellationToken cancellationToken = default);

    /// <summary>Creates <paramref name="count"/> recovery codes such as "K7PX-3MQD".</summary>
    RecoveryCodeSet GenerateRecoveryCodes(int count = 10);

    /// <summary>
    /// Returns the index of the matching hash, or -1. The caller must remove
    /// that hash so the code cannot be used again.
    /// </summary>
    int VerifyRecoveryCode(string code, IReadOnlyList<string> hashes);

    /// <summary>
    /// An encrypted token for a "remember this device" cookie. It is bound to
    /// <paramref name="securityStamp"/>: changing the stamp (password change,
    /// 2FA reset, "sign out everywhere") invalidates every remembered device.
    /// </summary>
    string IssueRememberDeviceToken(string userId, string securityStamp, TimeSpan lifetime);

    bool IsDeviceRemembered(string? token, string userId, string securityStamp);
}
