namespace IronNet.Recaptcha;

/// <summary>
/// Configuration options for <see cref="RecaptchaService"/>, bound from
/// the consuming application's configuration (e.g. appsettings.json).
/// </summary>
public class RecaptchaOptions
{
    /// <summary>
    /// The secret key issued by Google reCAPTCHA for server-side verification.
    /// </summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// The minimum score (0.0–1.0) required for a verification to be
    /// considered successful. Tokens scoring below this threshold are
    /// treated as likely bot traffic. Defaults to 0.5 per Google's guidance.
    /// </summary>
    public double MinimumScore { get; set; } = 0.5;
}