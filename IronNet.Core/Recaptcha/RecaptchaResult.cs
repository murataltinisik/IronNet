namespace IronNet.Core.Recaptcha;

/// <summary>
/// Represents the outcome of a reCAPTCHA v3 verification request.
/// </summary>
/// <param name="IsSuccess">
/// Whether the token was successfully validated by the provider
/// (i.e. the token itself was valid and not expired/reused), independent
/// of how human-like the interaction was judged to be.
/// </param>
/// <param name="Score">
/// A confidence score between 0.0 and 1.0, where 1.0 indicates a very
/// likely genuine human interaction and 0.0 indicates a very likely bot.
/// Consumers typically compare this against a threshold (e.g. 0.5) to
/// decide whether to allow the action.
/// </param>
/// <param name="Action">
/// The action name returned by the provider, echoing the action the
/// client declared when generating the token (e.g. "login", "signup").
/// Useful for verifying the token was used in its intended context.
/// </param>
public record RecaptchaResult(bool IsSuccess, double Score, string? Action = null);