using IronNet.Core.Options;
namespace IronNet.Recaptcha;

/// <summary>Bound from "IronNet:Services:Recaptcha".</summary>
public class RecaptchaOptions : IValidatedOptions
{
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// Global floor for the score. RecaptchaResult.IsSuccess is false below it;
    /// [RequireRecaptcha(MinimumScore = ...)] can only raise the bar per endpoint.
    /// </summary>
    public double MinimumScore { get; set; } = 0.5;

    /// <summary>
    /// Host names the token may have been solved on (Google returns it as
    /// "hostname"), e.g. ["app.example.com"]. Empty = not checked. Set it in
    /// production so tokens solved on another site with your site key are refused.
    /// </summary>
    public string[] AllowedHostnames { get; set; } = [];

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(SecretKey, "SecretKey")
        .Between(MinimumScore, 0, 1, "MinimumScore");
}
