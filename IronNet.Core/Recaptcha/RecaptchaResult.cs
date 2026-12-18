namespace IronNet.Core.Recaptcha;

/// <param name="IsSuccess">The token is genuine, unused and for an allowed host.</param>
/// <param name="Score">How human the client looked, 0..1 (1 for providers without scores).</param>
/// <param name="Action">The action the token was created for.</param>
/// <param name="HasActions">False for providers without actions (hCaptcha): the attribute's Action is not checked.</param>
public record RecaptchaResult(bool IsSuccess, double Score, string? Action = null, bool HasActions = true);
