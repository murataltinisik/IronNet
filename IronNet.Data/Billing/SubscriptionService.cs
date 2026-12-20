using IronNet.Core.Billing;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Billing;

/// <summary>The tenant, or the signed-in user when there is no tenant.</summary>
public sealed class DefaultSubscriptionOwner(ITenantContext? tenant = null, ICurrentUserService? user = null) : ISubscriptionOwner
{
    public string? OwnerId => tenant?.TenantId is { Length: > 0 } t ? t : user?.UserId;
}

/// <summary>
/// Subscriptions in the application's DbContext. Changes are saved with the caller's unit of work, so call
/// it from a command (a payment callback handler, a "change plan" command).
/// </summary>
public sealed class SubscriptionService<TContext>(TContext context, IOptions<BillingOptions> options, ISubscriptionOwner owner, TimeProvider? time = null)
    : ISubscriptions where TContext : DbContext
{
    private readonly BillingOptions _options = options.Value;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private SubscriptionState? _current;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public IReadOnlyList<PlanDefinition> Plans => _options.Plans.Values.Where(p => !p.Retired).ToList();

    public PlanDefinition Plan(string code)
        => _options.Plans.TryGetValue(code, out var plan) ? plan : throw new ArgumentException($"There is no plan \"{code}\".", nameof(code));

    public async Task<SubscriptionState> CurrentAsync(CancellationToken cancellationToken = default)
    {
        // A request can check several features and quotas; read the row once.
        if (_current is not null) return _current;
        string? id = owner.OwnerId;
        _current = id is null ? Default("", null) : await GetAsync(id, cancellationToken);
        return _current;
    }

    public async Task<SubscriptionState> GetAsync(string ownerId, CancellationToken cancellationToken = default)
        => State(ownerId, await Find(ownerId, cancellationToken));

    private async Task<BillingSubscription?> Find(string ownerId, CancellationToken ct)
        // A subscription started earlier in this unit of work is not in the database yet.
        => context.Set<BillingSubscription>().Local.FirstOrDefault(s => s.OwnerId == ownerId)
           ?? await context.Set<BillingSubscription>().FirstOrDefaultAsync(s => s.OwnerId == ownerId, ct);

    /// <summary>The subscription as it applies now, before the background service has written it.</summary>
    internal SubscriptionState State(string ownerId, BillingSubscription? row)
    {
        if (row is null) return Default(ownerId, null);
        var status = Effective(row, Now, _options.GraceDays);
        if (status == SubscriptionStatus.Expired) return Default(ownerId, row);
        return new SubscriptionState(ownerId, Plan(row.PlanCode), status, row.PeriodStart, row.PeriodEnd, row.TrialEndsAt,
            row.PendingPlanCode, row.Gateway, row.ExternalId);
    }

    internal static SubscriptionStatus Effective(BillingSubscription row, DateTime now, int graceDays)
    {
        if (row.Status == SubscriptionStatus.Expired) return SubscriptionStatus.Expired;
        if (now < row.PeriodEnd) return row.Status;
        // The period is over and no renewal arrived.
        if (row.Status == SubscriptionStatus.Cancelling) return SubscriptionStatus.Expired;
        var since = row.PastDueSince ?? row.PeriodEnd;
        return now < since.AddDays(graceDays) ? SubscriptionStatus.PastDue : SubscriptionStatus.Expired;
    }

    private SubscriptionState Default(string ownerId, BillingSubscription? expired)
    {
        // Free owners' usage resets every calendar month.
        var now = Now;
        var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return new SubscriptionState(ownerId, Plan(_options.DefaultPlan), expired is null ? null : SubscriptionStatus.Expired,
            start, start.AddMonths(1), null, null, expired?.Gateway, expired?.ExternalId);
    }

    private static DateTime Add(DateTime from, BillingInterval interval) => interval == BillingInterval.Year ? from.AddYears(1) : from.AddMonths(1);

    public async Task<SubscriptionState> StartAsync(string ownerId, string planCode, bool paid = false, string? gateway = null, string? externalId = null,
        CancellationToken cancellationToken = default)
    {
        var plan = Plan(planCode);
        var row = await Find(ownerId, cancellationToken);
        var now = Now;
        if (row is null)
        {
            row = new BillingSubscription { Id = Guid.NewGuid(), OwnerId = ownerId, CreatedAt = now };
            context.Add(row);
        }

        bool trial = !paid && plan.TrialDays > 0 && !row.TrialUsed;
        if (!paid && !trial && !plan.IsFree)
            throw new InvalidOperationException($"The plan \"{planCode}\" is paid: start it after the first payment (paid: true) or give it trial days.");

        row.PlanCode = plan.Code;
        row.PeriodStart = now;
        row.PendingPlanCode = null;
        row.PastDueSince = null;
        row.Gateway = gateway ?? row.Gateway;
        row.ExternalId = externalId ?? row.ExternalId;
        row.UpdatedAt = now;
        if (trial)
        {
            row.Status = SubscriptionStatus.Trialing;
            row.TrialUsed = true;
            row.TrialEndsAt = row.PeriodEnd = now.AddDays(plan.TrialDays);
        }
        else
        {
            row.Status = SubscriptionStatus.Active;
            row.TrialEndsAt = null;
            row.PeriodEnd = Add(now, plan.Interval);
        }
        return Changed(ownerId, row);
    }

    public async Task<SubscriptionState> RenewAsync(string ownerId, DateTime? paidUntil = null, CancellationToken cancellationToken = default)
    {
        var row = await Find(ownerId, cancellationToken) ?? throw new InvalidOperationException($"{ownerId} has no subscription to renew.");
        var now = Now;
        bool expired = Effective(row, now, _options.GraceDays) == SubscriptionStatus.Expired;
        // Gateways report a renewal around the period boundary, sometimes a little before it.
        bool rolls = expired || row.PeriodEnd <= now.AddDays(1);
        if (rolls && row.PendingPlanCode is not null)
        {
            row.PlanCode = row.PendingPlanCode;
            row.PendingPlanCode = null;
        }
        var plan = Plan(row.PlanCode);
        if (expired)
        {
            // Paid after the grace days: a new period from today.
            row.PeriodStart = now;
            row.PeriodEnd = paidUntil ?? Add(now, plan.Interval);
        }
        else
        {
            // Paid in time (or early, or during the trial): the next period follows the current one.
            if (row.PeriodEnd <= now) row.PeriodStart = row.PeriodEnd;
            row.PeriodEnd = paidUntil ?? Add(row.PeriodEnd, plan.Interval);
        }
        row.Status = SubscriptionStatus.Active;
        row.TrialEndsAt = null;
        row.PastDueSince = null;
        row.UpdatedAt = now;
        return Changed(ownerId, row);
    }

    public async Task<SubscriptionState> ChangePlanAsync(string ownerId, string planCode, bool atPeriodEnd = false, CancellationToken cancellationToken = default)
    {
        var plan = Plan(planCode);
        var row = await Find(ownerId, cancellationToken);
        if (row is null || Effective(row, Now, _options.GraceDays) == SubscriptionStatus.Expired)
            return await StartAsync(ownerId, planCode, plan.IsFree, cancellationToken: cancellationToken);
        if (atPeriodEnd) row.PendingPlanCode = plan.Code;
        else
        {
            row.PlanCode = plan.Code;
            row.PendingPlanCode = null;
        }
        row.UpdatedAt = Now;
        return Changed(ownerId, row);
    }

    public async Task<SubscriptionState> CancelAsync(string ownerId, bool immediately = false, CancellationToken cancellationToken = default)
    {
        var row = await Find(ownerId, cancellationToken);
        if (row is null) return Default(ownerId, null);
        var now = Now;
        row.Status = immediately ? SubscriptionStatus.Expired : SubscriptionStatus.Cancelling;
        if (immediately) row.PeriodEnd = now;
        row.PendingPlanCode = null;
        row.UpdatedAt = now;
        return Changed(ownerId, row);
    }

    public async Task<SubscriptionState> MarkPastDueAsync(string ownerId, CancellationToken cancellationToken = default)
    {
        var row = await Find(ownerId, cancellationToken) ?? throw new InvalidOperationException($"{ownerId} has no subscription.");
        if (row.Status != SubscriptionStatus.PastDue) row.PastDueSince = Now;
        row.Status = SubscriptionStatus.PastDue;
        row.UpdatedAt = Now;
        return Changed(ownerId, row);
    }

    public Task<string?> FindOwnerAsync(string gateway, string externalId, CancellationToken cancellationToken = default)
        => context.Set<BillingSubscription>().Where(s => s.Gateway == gateway && s.ExternalId == externalId)
            .Select(s => s.OwnerId).FirstOrDefaultAsync(cancellationToken);

    private SubscriptionState Changed(string ownerId, BillingSubscription row)
    {
        var state = State(ownerId, row);
        if (_current?.OwnerId == ownerId) _current = state;
        return state;
    }
}
