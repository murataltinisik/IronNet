using IronNet.Core.Attributes;
using IronNet.Core.Billing;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// [RequiresPlanFeature]: 402 when the caller's plan lacks the feature. Runs next to FeatureGate, before
/// validation, so a free user learns about the plan before fixing their input.
/// </summary>
public class PlanFeatureBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly string[] Features = typeof(TRequest)
        .GetCustomAttributes(typeof(RequiresPlanFeatureAttribute), inherit: true)
        .Cast<RequiresPlanFeatureAttribute>()
        .Select(a => a.Feature)
        .ToArray();

    private readonly IQuotas? _quotas;
    private readonly ILocalizationService? _localization;

    public PlanFeatureBehavior(IQuotas? quotas = null, ILocalizationService? localization = null)
    {
        _quotas = quotas;
        _localization = localization;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Features.Length == 0) return await next(cancellationToken);
        if (_quotas is null)
            throw new InvalidOperationException($"{typeof(TRequest).Name} has [RequiresPlanFeature] but billing is not registered. Call services.AddIronNetBilling<TContext>(configuration).");

        foreach (string feature in Features)
            if (!await _quotas.HasFeatureAsync(feature, cancellationToken))
                throw new PlanFeatureRequiredException(feature, Text(_localization, "Exceptions.Plan.FeatureRequired", "Your plan does not include this feature.", feature));

        return await next(cancellationToken);
    }

    internal static string Text(ILocalizationService? localization, string key, string fallback, params object[] args)
    {
        string? text = localization?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }
}

/// <summary>
/// [ConsumesQuota]: uses the plan's limit before the handler runs. It sits inside the transaction, so the
/// use is rolled back with a failed command; on a query (no transaction) it stays used.
/// </summary>
public class QuotaBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly ConsumesQuotaAttribute[] Quotas = typeof(TRequest)
        .GetCustomAttributes(typeof(ConsumesQuotaAttribute), inherit: true)
        .Cast<ConsumesQuotaAttribute>()
        .ToArray();

    private readonly IQuotas? _quotas;

    public QuotaBehavior(IQuotas? quotas = null) => _quotas = quotas;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Quotas.Length == 0) return await next(cancellationToken);
        if (_quotas is null)
            throw new InvalidOperationException($"{typeof(TRequest).Name} has [ConsumesQuota] but billing is not registered. Call services.AddIronNetBilling<TContext>(configuration).");

        foreach (var quota in Quotas) await _quotas.ConsumeAsync(quota.Metric, quota.Amount, cancellationToken);
        return await next(cancellationToken);
    }
}
