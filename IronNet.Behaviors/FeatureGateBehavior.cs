using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Features;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Stops requests marked [FeatureGate("X")] while feature X is off for the
/// caller, with 404 so a hidden feature looks like it does not exist. Runs
/// after authentication: targeting by user, role and tenant needs them.
/// </summary>
public class FeatureGateBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private static readonly string[] Features = typeof(TRequest)
        .GetCustomAttributes(typeof(FeatureGateAttribute), inherit: true)
        .Cast<FeatureGateAttribute>()
        .Select(a => a.Feature)
        .ToArray();

    private readonly IFeatureFlags? _features;
    private readonly ILocalizationService? _localization;

    public FeatureGateBehavior() : this(null, null) { }

    public FeatureGateBehavior(IFeatureFlags? features, ILocalizationService? localization)
    {
        _features = features;
        _localization = localization;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Features.Length == 0) return await next(cancellationToken);

        if (_features is null)
            throw new InvalidOperationException($"{typeof(TRequest).Name} has [FeatureGate] but feature flags are not registered. Call services.AddIronNetFeatureFlags(configuration).");

        foreach (string feature in Features)
        {
            if (!await _features.IsEnabledAsync(feature, cancellationToken))
            {
                string? text = _localization?.Translate("Exceptions.Feature.Disabled");
                throw new NotFoundException(string.IsNullOrEmpty(text) || text == "Exceptions.Feature.Disabled" ? "This feature is not available." : text);
            }
        }

        return await next(cancellationToken);
    }
}
