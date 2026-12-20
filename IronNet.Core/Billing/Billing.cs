using IronNet.Core.Exceptions;

namespace IronNet.Core.Billing;

public enum BillingInterval
{
    Month,
    Year
}

/// <summary>
/// A plan from "IronNet:Services:Billing:Plans:{code}": what it costs, which features it opens and how much of
/// each metered thing it allows.
/// </summary>
public sealed class PlanDefinition
{
    /// <summary>The key under Plans ("free", "pro"); filled in by the framework.</summary>
    public string Code { get; set; } = "";

    /// <summary>Language key of the plan's name; "Plans.{code}" when empty.</summary>
    public string? NameKey { get; set; }

    /// <summary>Price per <see cref="Interval"/>; 0 for a free plan.</summary>
    public decimal Price { get; set; }

    public string Currency { get; set; } = "TRY";

    public BillingInterval Interval { get; set; } = BillingInterval.Month;

    /// <summary>Days of trial when a subscription to this plan starts (0: none).</summary>
    public int TrialDays { get; set; }

    /// <summary>Features the plan opens: <c>[RequiresPlanFeature("Exports")]</c>.</summary>
    public List<string> Features { get; set; } = [];

    /// <summary>
    /// Limits by metric: "Invoices": 100 per billing period, "Users": 5 at a time (with an
    /// <see cref="IUsageCounter"/>). -1 is unlimited; a metric that is not listed is not included (0).
    /// </summary>
    public Dictionary<string, long> Limits { get; set; } = [];

    /// <summary>Stripe price id (price_…) for Stripe subscriptions.</summary>
    public string? StripePriceId { get; set; }

    /// <summary>iyzico pricing plan reference code for iyzico subscriptions.</summary>
    public string? IyzicoPlanCode { get; set; }

    /// <summary>Plans that are no longer sold but still serve their subscribers.</summary>
    public bool Retired { get; set; }

    public bool IsFree => Price == 0;

    public bool Has(string feature) => Features.Contains(feature, StringComparer.OrdinalIgnoreCase);

    /// <summary>The limit of <paramref name="metric"/>; null is unlimited, 0 not included.</summary>
    public long? LimitOf(string metric)
    {
        foreach (var (key, value) in Limits)
            if (string.Equals(key, metric, StringComparison.OrdinalIgnoreCase)) return value < 0 ? null : value;
        return 0;
    }
}

public enum SubscriptionStatus
{
    Trialing,
    Active,
    /// <summary>The renewal was not paid; the plan still applies during the grace days.</summary>
    PastDue,
    /// <summary>Cancelled at the end of the period; the plan applies until then.</summary>
    Cancelling,
    /// <summary>Ended; the owner is on the default plan.</summary>
    Expired
}

/// <summary>An owner's (tenant's, or user's without multi-tenancy) subscription as it applies now.</summary>
public sealed record SubscriptionState(
    string OwnerId,
    PlanDefinition Plan,
    SubscriptionStatus? Status,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    DateTime? TrialEndsAt,
    string? PendingPlanCode,
    string? Gateway,
    string? ExternalId)
{
    /// <summary>True when the owner has no paid subscription and is on the default plan.</summary>
    public bool IsDefault => Status is null or SubscriptionStatus.Expired;
}

/// <summary>Usage of one metric in the current period.</summary>
public sealed record QuotaUsage(string Metric, long Used, long? Limit)
{
    public long? Remaining => Limit is { } limit ? Math.Max(0, limit - Used) : null;
}

/// <summary>Plans, subscriptions and their periods.</summary>
public interface ISubscriptions
{
    IReadOnlyList<PlanDefinition> Plans { get; }

    PlanDefinition Plan(string code);

    /// <summary>The current owner's subscription (the default plan when none).</summary>
    Task<SubscriptionState> CurrentAsync(CancellationToken cancellationToken = default);

    Task<SubscriptionState> GetAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts (or replaces) the owner's subscription. With the plan's trial days it starts <c>Trialing</c>;
    /// a paid plan without a trial starts <c>Active</c> only when <paramref name="paid"/> (after the first
    /// payment), otherwise <c>PastDue</c> until <see cref="RenewAsync"/>.
    /// </summary>
    Task<SubscriptionState> StartAsync(string ownerId, string planCode, bool paid = false, string? gateway = null, string? externalId = null,
        CancellationToken cancellationToken = default);

    /// <summary>A paid renewal: the next period starts (or the trial/past-due one is settled).</summary>
    Task<SubscriptionState> RenewAsync(string ownerId, DateTime? paidUntil = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Upgrades now (the period continues; usage carries over) or, with <paramref name="atPeriodEnd"/>,
    /// switches when the period ends (downgrades).
    /// </summary>
    Task<SubscriptionState> ChangePlanAsync(string ownerId, string planCode, bool atPeriodEnd = false, CancellationToken cancellationToken = default);

    /// <summary>Cancels at the end of the period, or at once with <paramref name="immediately"/>.</summary>
    Task<SubscriptionState> CancelAsync(string ownerId, bool immediately = false, CancellationToken cancellationToken = default);

    /// <summary>A failed renewal payment: the subscription becomes <c>PastDue</c> (grace days apply).</summary>
    Task<SubscriptionState> MarkPastDueAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>The owner whose subscription carries <paramref name="externalId"/> (gateway webhooks).</summary>
    Task<string?> FindOwnerAsync(string gateway, string externalId, CancellationToken cancellationToken = default);
}

/// <summary>Metered limits of the current owner's plan.</summary>
public interface IQuotas
{
    Task<bool> HasFeatureAsync(string feature, CancellationToken cancellationToken = default);

    Task<QuotaUsage> UsageAsync(string metric, CancellationToken cancellationToken = default);

    /// <summary>Usage of every metric the plan lists.</summary>
    Task<IReadOnlyList<QuotaUsage>> UsagesAsync(CancellationToken cancellationToken = default);

    /// <summary>Uses <paramref name="amount"/> of the metric or throws <see cref="QuotaExceededException"/>; atomic across instances.</summary>
    Task ConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default);

    Task<bool> TryConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default);

    /// <summary>Gives back usage (a deleted invoice, a failed export).</summary>
    Task ReleaseAsync(string metric, long amount = 1, CancellationToken cancellationToken = default);
}

/// <summary>
/// The live count of a metric that is a number of things rather than a use per period, e.g. users or
/// projects: <c>Metric =&gt; "Users"; CountAsync =&gt; db.Users.CountAsync()</c>. For such metrics a
/// consume checks <c>count + amount ≤ limit</c> and records nothing.
/// </summary>
public interface IUsageCounter
{
    string Metric { get; }

    Task<long> CountAsync(string ownerId, CancellationToken cancellationToken = default);
}

/// <summary>Who a subscription belongs to: the tenant, or the user when the request has no tenant.</summary>
public interface ISubscriptionOwner
{
    string? OwnerId { get; }
}

/// <summary>The plan does not include a feature. Answered with 402 Payment Required.</summary>
public sealed class PlanFeatureRequiredException(string feature, string message) : SafeException(message)
{
    public string Feature { get; } = feature;
    public override int StatusCode => 402;
}

/// <summary>A plan limit is reached. Answered with 402 Payment Required.</summary>
public sealed class QuotaExceededException(string metric, long? limit, long used, string message) : SafeException(message)
{
    public string Metric { get; } = metric;
    public long? Limit { get; } = limit;
    public long Used { get; } = used;
    public override int StatusCode => 402;
}
