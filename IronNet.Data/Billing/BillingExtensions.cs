using IronNet.Core.Billing;
using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Billing;

/// <summary>Told when the background service changes a subscription (send "your trial ended" mails here).</summary>
public interface ISubscriptionObserver
{
    Task ChangedAsync(string ownerId, SubscriptionStatus from, SubscriptionStatus to, CancellationToken cancellationToken);
}

public static class BillingExtensions
{
    /// <summary>Maps "Subscriptions" and "QuotaUsages". Call in OnModelCreating, then add a migration.</summary>
    public static ModelBuilder ApplyIronNetBilling(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BillingSubscription>(b =>
        {
            b.ToTable("Subscriptions");
            b.HasKey(s => s.Id);
            b.Property(s => s.OwnerId).HasMaxLength(200).IsRequired();
            b.Property(s => s.PlanCode).HasMaxLength(100).IsRequired();
            b.Property(s => s.PendingPlanCode).HasMaxLength(100);
            b.Property(s => s.Gateway).HasMaxLength(50);
            b.Property(s => s.ExternalId).HasMaxLength(200);
            b.HasIndex(s => s.OwnerId).IsUnique();
            b.HasIndex(s => new { s.Gateway, s.ExternalId });
            b.HasIndex(s => new { s.Status, s.PeriodEnd });
        });
        modelBuilder.Entity<QuotaUsageRecord>(b =>
        {
            b.ToTable("QuotaUsages");
            b.HasKey(u => u.Id);
            b.Property(u => u.OwnerId).HasMaxLength(200).IsRequired();
            b.Property(u => u.Metric).HasMaxLength(100).IsRequired();
            b.HasIndex(u => new { u.OwnerId, u.Metric, u.PeriodStart }).IsUnique();
        });
        return modelBuilder;
    }

    /// <summary>
    /// Plans, subscriptions and quotas (options "IronNet:Services:Billing"): <see cref="ISubscriptions"/>,
    /// <see cref="IQuotas"/>, the pipeline's [RequiresPlanFeature] / [ConsumesQuota] and a background service that
    /// ends trials, past-due and cancelled subscriptions. Requires <c>ApplyIronNetBilling()</c> in the model.
    /// Register live counters with <c>services.AddScoped&lt;IUsageCounter, UserCounter&gt;()</c>.
    /// </summary>
    public static IServiceCollection AddIronNetBilling<TContext>(this IServiceCollection services, IConfiguration? configuration)
        where TContext : DbContext
    {
        if (configuration is not null) services.AddIronNetOptions<BillingOptions>(configuration, "IronNet:Services:Billing");
        else services.AddOptions<BillingOptions>();
        services.PostConfigure<BillingOptions>(o =>
        {
            foreach (var (code, plan) in o.Plans) plan.Code = code;
        });
        services.TryAddScoped<ISubscriptionOwner, DefaultSubscriptionOwner>();
        services.TryAddScoped<ISubscriptions, SubscriptionService<TContext>>();
        services.TryAddScoped<IQuotas, QuotaService<TContext>>();
        services.AddHostedService<SubscriptionMaintenanceService<TContext>>();
        return services;
    }
}

/// <summary>
/// Writes what time has already decided: trials and periods that ran out without payment become PastDue,
/// and after the grace days (or a cancellation's period end) Expired. Reads already apply this; the
/// service keeps the rows honest for reports and tells <see cref="ISubscriptionObserver"/>s.
/// </summary>
public sealed class SubscriptionMaintenanceService<TContext>(
    IServiceScopeFactory scopeFactory, IOptions<BillingOptions> options, ILogger<SubscriptionMaintenanceService<TContext>> logger,
    TimeProvider? time = null) : BackgroundService where TContext : DbContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Subscription maintenance failed");
            }
            await Task.Delay(TimeSpan.FromMinutes(options.Value.MaintenanceIntervalMinutes), stoppingToken).ContinueWith(_ => { });
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var observers = scope.ServiceProvider.GetServices<ISubscriptionObserver>().ToList();
        var now = _time.GetUtcNow().UtcDateTime;
        var due = await context.Set<BillingSubscription>()
            .Where(s => s.Status != SubscriptionStatus.Expired && s.PeriodEnd <= now)
            .OrderBy(s => s.PeriodEnd).Take(500).ToListAsync(cancellationToken);

        var changes = new List<(string Owner, SubscriptionStatus From, SubscriptionStatus To)>();
        foreach (var row in due)
        {
            var next = SubscriptionService<TContext>.Effective(row, now, options.Value.GraceDays);
            if (next == row.Status) continue;
            changes.Add((row.OwnerId, row.Status, next));
            if (next == SubscriptionStatus.PastDue) row.PastDueSince ??= row.PeriodEnd;
            row.Status = next;
            row.UpdatedAt = now;
        }
        await context.SaveChangesAsync(cancellationToken);
        foreach (var (owner, from, to) in changes)
            foreach (var observer in observers)
                await observer.ChangedAsync(owner, from, to, cancellationToken);
        return changes.Count;
    }
}
