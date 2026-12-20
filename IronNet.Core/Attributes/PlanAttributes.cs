namespace IronNet.Core.Attributes;

/// <summary>
/// The request needs a feature of the caller's plan; without it, 402 ("Exceptions.Plan.FeatureRequired").
/// <code>[RequiresPlanFeature("Exports")] public class ExportOrdersQuery : IRequest&lt;FileResult&gt;</code>
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RequiresPlanFeatureAttribute(string feature) : Attribute
{
    public string Feature { get; } = feature;
}

/// <summary>
/// The request uses <see cref="Amount"/> of a plan limit; past the limit, 402 ("Exceptions.Quota.Exceeded").
/// On an ICommand the use is part of the transaction, so a failed command uses nothing.
/// <code>[ConsumesQuota("Invoices")] public class CreateInvoiceCommand : ICommand&lt;Guid&gt;</code>
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ConsumesQuotaAttribute(string metric) : Attribute
{
    public string Metric { get; } = metric;
    public long Amount { get; init; } = 1;
}
