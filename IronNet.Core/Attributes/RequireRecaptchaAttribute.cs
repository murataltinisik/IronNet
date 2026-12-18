namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a request as requiring a valid reCAPTCHA v3 token before it
/// reaches its handler. Verified by RequireRecaptchaBehavior. The request
/// must also implement IRecaptchaRequest to carry the token itself.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class RequireRecaptchaAttribute : Attribute
{
    /// <summary>
    /// The lowest score (0.0 = almost certainly a bot, 1.0 = almost
    /// certainly a human) accepted for this request. Defaults to 0.5,
    /// Google's own suggested starting point; raise it for endpoints that
    /// attract more abuse. RecaptchaOptions.MinimumScore is a global floor
    /// applied first: this value can only make the check stricter.
    /// </summary>
    public double MinimumScore { get; set; } = 0.5;

    /// <summary>
    /// The action name the frontend passed to grecaptcha.execute (e.g.
    /// "login"). When set, a token generated for any other action is
    /// rejected, so a token obtained on one page cannot be replayed against
    /// another endpoint. Leave null to skip the action check.
    /// </summary>
    public string? Action { get; set; }
}
