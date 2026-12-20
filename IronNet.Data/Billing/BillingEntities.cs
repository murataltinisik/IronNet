using IronNet.Core.Billing;

namespace IronNet.Data.Billing;

/// <summary>One owner's subscription row ("Subscriptions").</summary>
public sealed class BillingSubscription
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string PlanCode { get; set; } = "";
    public SubscriptionStatus Status { get; set; }
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public DateTime? TrialEndsAt { get; set; }
    /// <summary>A trial is given once per owner.</summary>
    public bool TrialUsed { get; set; }
    public DateTime? PastDueSince { get; set; }
    /// <summary>Plan that takes over when the period ends (downgrades).</summary>
    public string? PendingPlanCode { get; set; }
    public string? Gateway { get; set; }
    /// <summary>The gateway's subscription id (Stripe sub_…, iyzico reference code).</summary>
    public string? ExternalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Use of a metered limit in one usage period ("QuotaUsages").</summary>
public sealed class QuotaUsageRecord
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string Metric { get; set; } = "";
    public DateTime PeriodStart { get; set; }
    public long Used { get; set; }
}
