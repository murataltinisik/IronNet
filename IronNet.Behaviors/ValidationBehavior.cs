using FluentValidation;
using FluentValidation.Results;
using IronNet.Behaviors.Validation;
using IronNet.Core.Interfaces;
using MediatR;
using ValidationResult = FluentValidation.Results.ValidationResult;

namespace IronNet.Behaviors;

/// <summary>
/// Runs all registered FluentValidation validators for the current
/// request before it reaches the handler. If any validator produces
/// failures, a <see cref="ValidationException"/> is thrown and the
/// pipeline stops — the handler is never invoked. Messages written as
/// language keys (<c>.WithMessage("Validation.Order.Empty")</c>) are translated
/// into the request's language when an ILocalizationService is registered.
/// </summary>
public class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;
    private readonly ILocalizationService? _localization;

    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators)
    {
        _validators = validators;
    }

    /// <summary>
    /// Used by the container. Localization is taken as a sequence so the
    /// behavior also works in applications that do not register it.
    /// </summary>
    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators, IEnumerable<ILocalizationService> localization)
    {
        _validators = validators;
        _localization = localization.FirstOrDefault();
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        // No validators registered for this request type -> skip validation
        // entirely and proceed straight to the next step in the pipeline.
        if (!_validators.Any())
        {
            return await next(cancellationToken);
        }

        var context = new ValidationContext<TRequest>(request);

        // Run every validator concurrently rather than awaiting them one
        // by one, since they operate independently on the same request.
        ValidationResult[] results = await Task.WhenAll(
            _validators.Select(v => v.ValidateAsync(context, cancellationToken)));

        // Flatten each validator's error list into a single collection,
        // discarding any null entries defensively.
        List<ValidationFailure> failures = results
            .SelectMany(result => result.Errors)
            .Where(failure => failure is not null)
            .ToList();

        // Any failures found -> abort the pipeline here. The handler and
        // any behaviors further down the chain (caching, transaction,
        // etc.) never run for an invalid request.
        if (failures.Any())
        {
            if (_localization is not null)
            {
                failures = failures.Select(f => ValidationLocalization.Translate(f, _localization)).ToList();
            }
            throw new ValidationException(failures);
        }

        // Validation passed -> continue to the next step in the pipeline.
        return await next(cancellationToken);
    }
}