namespace IronNet.Core.Recaptcha;

/// <summary>
/// Implemented by requests marked with RequireRecaptchaAttribute, so
/// RequireRecaptchaBehavior can read the client's reCAPTCHA token without
/// knowing the concrete request type.
/// </summary>
public interface IRecaptchaRequest
{
    string RecaptchaToken { get; }
}