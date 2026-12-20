using IronNet.Core.Billing;
using IronNet.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Billing;

/// <summary>
/// Plan features and limits. Period metrics are counted in "QuotaUsages" with one atomic UPDATE per use
/// (… SET Used = Used + n WHERE Used + n &lt;= limit), so instances cannot both take the last unit.
/// </summary>
public sealed class QuotaService<TContext>(TContext context, ISubscriptions subscriptions, IEnumerable<IUsageCounter> counters,
    ILocalizationService? localization = null, TimeProvider? time = null) : IQuotas where TContext : DbContext
{
    private const string InMemoryProvider = "Microsoft.EntityFrameworkCore.InMemory";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<bool> HasFeatureAsync(string feature, CancellationToken cancellationToken = default)
        => (await subscriptions.CurrentAsync(cancellationToken)).Plan.Has(feature);

    private IUsageCounter? Counter(string metric) => counters.FirstOrDefault(c => string.Equals(c.Metric, metric, StringComparison.OrdinalIgnoreCase));

    /// <summary>Usage resets monthly from the subscription's start, also on yearly plans.</summary>
    internal static DateTime UsagePeriod(DateTime periodStart, DateTime now)
    {
        var start = periodStart;
        int months = (now.Year - start.Year) * 12 + now.Month - start.Month;
        var candidate = start.AddMonths(Math.Max(0, months));
        if (candidate > now) candidate = start.AddMonths(Math.Max(0, months - 1));
        return candidate;
    }

    public async Task<QuotaUsage> UsageAsync(string metric, CancellationToken cancellationToken = default)
    {
        var state = await subscriptions.CurrentAsync(cancellationToken);
        return new QuotaUsage(metric, await UsedAsync(state, metric, cancellationToken), state.Plan.LimitOf(metric));
    }

    public async Task<IReadOnlyList<QuotaUsage>> UsagesAsync(CancellationToken cancellationToken = default)
    {
        var state = await subscriptions.CurrentAsync(cancellationToken);
        var list = new List<QuotaUsage>();
        foreach (var metric in state.Plan.Limits.Keys)
            list.Add(new QuotaUsage(metric, await UsedAsync(state, metric, cancellationToken), state.Plan.LimitOf(metric)));
        return list;
    }

    private async Task<long> UsedAsync(SubscriptionState state, string metric, CancellationToken ct)
    {
        if (Counter(metric) is { } counter) return await counter.CountAsync(state.OwnerId, ct);
        var period = UsagePeriod(state.PeriodStart, _time.GetUtcNow().UtcDateTime);
        var local = Local(state.OwnerId, metric, period);
        if (local is not null) return local.Used;
        return await context.Set<QuotaUsageRecord>().AsNoTracking()
            .Where(u => u.OwnerId == state.OwnerId && u.Metric == metric && u.PeriodStart == period)
            .Select(u => u.Used).FirstOrDefaultAsync(ct);
    }

    private QuotaUsageRecord? Local(string owner, string metric, DateTime period)
        => context.Set<QuotaUsageRecord>().Local.FirstOrDefault(u => u.OwnerId == owner && u.Metric == metric && u.PeriodStart == period);

    public async Task ConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)
    {
        if (!await TryConsumeAsync(metric, amount, cancellationToken))
        {
            var usage = await UsageAsync(metric, cancellationToken);
            string fallback = "You have reached your plan's limit.";
            string? text = localization?.Translate("Exceptions.Quota.Exceeded", metric, usage.Limit?.ToString() ?? "∞");
            throw new QuotaExceededException(metric, usage.Limit, usage.Used,
                string.IsNullOrEmpty(text) || text == "Exceptions.Quota.Exceeded" ? fallback : text);
        }
    }

    public async Task<bool> TryConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var state = await subscriptions.CurrentAsync(cancellationToken);
        long? limit = state.Plan.LimitOf(metric);
        if (limit is { } max && amount > max) return false;

        if (Counter(metric) is { } counter)
            return limit is null || await counter.CountAsync(state.OwnerId, cancellationToken) + amount <= limit;

        var period = UsagePeriod(state.PeriodStart, _time.GetUtcNow().UtcDateTime);
        string owner = state.OwnerId;

        // Uses added earlier in this unit of work are not in the database yet.
        if (Local(owner, metric, period) is { } pending)
        {
            if (limit is { } l && pending.Used + amount > l) return false;
            pending.Used += amount;
            return true;
        }

        var rows = context.Set<QuotaUsageRecord>().Where(u => u.OwnerId == owner && u.Metric == metric && u.PeriodStart == period);
        if (context.Database.ProviderName != InMemoryProvider)
        {
            var allowed = limit is { } l ? rows.Where(u => u.Used + amount <= l) : rows;
            if (await allowed.ExecuteUpdateAsync(s => s.SetProperty(u => u.Used, u => u.Used + amount), cancellationToken) > 0) return true;
            if (await rows.AnyAsync(cancellationToken)) return false;
        }
        else if (await rows.FirstOrDefaultAsync(cancellationToken) is { } existing)
        {
            if (limit is { } l && existing.Used + amount > l) return false;
            existing.Used += amount;
            return true;
        }

        // First use in this period; the unique index stops a parallel first use from adding a second row.
        context.Add(new QuotaUsageRecord { Id = Guid.NewGuid(), OwnerId = owner, Metric = metric, PeriodStart = period, Used = amount });
        return true;
    }

    public async Task ReleaseAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (Counter(metric) is not null) return;
        var state = await subscriptions.CurrentAsync(cancellationToken);
        var period = UsagePeriod(state.PeriodStart, _time.GetUtcNow().UtcDateTime);
        if (Local(state.OwnerId, metric, period) is { } pending)
        {
            pending.Used = Math.Max(0, pending.Used - amount);
            return;
        }
        var rows = context.Set<QuotaUsageRecord>().Where(u => u.OwnerId == state.OwnerId && u.Metric == metric && u.PeriodStart == period);
        if (context.Database.ProviderName != InMemoryProvider)
            await rows.ExecuteUpdateAsync(s => s.SetProperty(u => u.Used, u => u.Used > amount ? u.Used - amount : 0), cancellationToken);
        else if (await rows.FirstOrDefaultAsync(cancellationToken) is { } existing)
            existing.Used = Math.Max(0, existing.Used - amount);
    }
}
