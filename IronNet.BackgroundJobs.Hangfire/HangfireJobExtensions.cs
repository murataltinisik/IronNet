using System.Reflection;
using Hangfire;
using Hangfire.Common;
using IronNet.Core.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IronNet.BackgroundJobs.Hangfire;

public static class HangfireJobExtensions
{
    /// <summary>
    /// Runs IronNet jobs on Hangfire instead of the built-in worker. Hangfire
    /// itself (storage, server, dashboard) is set up by the application with
    /// AddHangfire / AddHangfireServer. Handlers and recurring jobs are
    /// declared exactly as with AddIronNetBackgroundJobs; storage choices on
    /// the builder (UseEntityFramework, UseInMemory) are ignored, Hangfire stores the jobs.
    /// <example>
    /// services.AddHangfire(c => c.UseSqlServerStorage(connectionString));
    /// services.AddHangfireServer();
    /// services.AddIronNetHangfireJobs(jobs => jobs
    ///     .AddHandlersFromAssembly(typeof(Program).Assembly)
    ///     .AddRecurring&lt;CleanupJob&gt;("cleanup", "0 3 * * *"));
    /// </example>
    /// </summary>
    public static IServiceCollection AddIronNetHangfireJobs(this IServiceCollection services, Action<BackgroundJobBuilder>? configure = null)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.Replace(ServiceDescriptor.Scoped<IBackgroundJobQueue, HangfireJobQueue>());
        services.TryAddTransient(typeof(HangfireJobRunner<>));

        configure?.Invoke(new BackgroundJobBuilder(services));

        services.AddHostedService<HangfireRecurringJobRegistration>();
        return services;
    }

    /// <summary>
    /// Adds or updates a Hangfire recurring job that runs <paramref name="job"/>
    /// with its IronNet handler. The id is the stable name of the schedule.
    /// </summary>
    public static void AddOrUpdateIronNetJob<TJob>(this IRecurringJobManager manager, string id, TJob job, string cron, TimeZoneInfo? timeZone = null)
        where TJob : IBackgroundJob
    {
        manager.AddOrUpdate(id, Job.FromExpression<HangfireJobRunner<TJob>>(runner => runner.RunAsync(Guid.Empty, job, CancellationToken.None)),
            cron, new RecurringJobOptions { TimeZone = timeZone ?? TimeZoneInfo.Utc });
    }

    internal static readonly MethodInfo AddOrUpdateMethod = typeof(HangfireJobExtensions).GetMethod(nameof(AddOrUpdateIronNetJob))!;
}

/// <summary>
/// Hands the recurring jobs declared with AddRecurring to Hangfire at startup.
/// Hangfire keeps recurring jobs in its storage, so every instance writing the
/// same definition is harmless: the last write wins and it is the same.
/// </summary>
internal sealed class HangfireRecurringJobRegistration(IEnumerable<RecurringJob> jobs, IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        RecurringJob[] all = jobs.ToArray();
        if (all.Length == 0) return Task.CompletedTask;

        var manager = services.GetService<IRecurringJobManager>()
                      ?? throw new InvalidOperationException("IRecurringJobManager is not registered: call services.AddHangfire(...) before AddIronNetHangfireJobs.");

        foreach (RecurringJob recurring in all)
        {
            IBackgroundJob job = recurring.Factory();
            HangfireJobExtensions.AddOrUpdateMethod.MakeGenericMethod(job.GetType())
                .Invoke(null, [manager, recurring.Name, job, recurring.Schedule.Expression, recurring.TimeZone]);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
