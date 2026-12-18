using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Verifies the client's reCAPTCHA v3 token for requests marked with
/// <see cref="RequireRecaptchaAttribute"/>, rejecting likely bots before
/// any validation, database access, or handler logic runs. Requests
/// without the attribute pass through untouched.
/// </summary>
public class RequireRecaptchaBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IRecaptchaService _recaptchaService;
    private readonly ILocalizationService _localizationService;

    public RequireRecaptchaBehavior(IRecaptchaService recaptchaService, ILocalizationService localizationService)
    {
        _recaptchaService = recaptchaService;
        _localizationService = localizationService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        // Read the attribute once from the request type; it carries the
        // expected action name and the minimum accepted score.
        var attribute = typeof(TRequest)
            .GetCustomAttributes(typeof(RequireRecaptchaAttribute), inherit: true)
            .Cast<RequireRecaptchaAttribute>()
            .FirstOrDefault();

        // Not marked: this request doesn't need reCAPTCHA, skip straight on.
        if (attribute is null)
            return await next(cancellationToken);

        // Marked with the attribute but not carrying a token is a developer
        // mistake, not a client error — fail loudly instead of silently
        // letting the request through unverified.
        if (request is not IRecaptchaRequest recaptchaRequest)
            throw new InvalidOperationException(_localizationService.Translate("Exceptions.Recaptcha.InvalidRequest"));

        // Ask Google whether the token is genuine and how human the client looked.
        var result = await _recaptchaService.VerifyAsync(recaptchaRequest.RecaptchaToken, cancellationToken);

        // All of these must hold:
        // - IsSuccess: the token is genuine, unexpired, and hasn't been used before.
        // - Action: when the attribute names one, the token was generated
        //   for this endpoint, so a token issued on one page (e.g. "login")
        //   can't be replayed against another (e.g. "register").
        // - Score: the client looked human enough for this endpoint's threshold.
        bool actionMatches = string.IsNullOrEmpty(attribute.Action)
                             || !result.HasActions
                             || string.Equals(result.Action, attribute.Action, StringComparison.Ordinal);

        bool isValid = result.IsSuccess
                       && actionMatches
                       && result.Score >= attribute.MinimumScore;

        // Deliberately one generic message for every failure reason, so a
        // bot can't learn which check it failed and adjust accordingly.
        if (!isValid)
            throw new RecaptchaValidationException(_localizationService.Translate("Exceptions.Recaptcha.Invalid"));

        return await next(cancellationToken);
    }
}