namespace IronNet.Core.Jobs;

/// <summary>
/// The data of one unit of background work ("send this report to this
/// user"). It is serialized to JSON and stored until a worker runs it, so it
/// must be a small record of plain values. The work itself lives in an
/// <see cref="IBackgroundJobHandler{TJob}"/>.
/// </summary>
public interface IBackgroundJob;

/// <summary>
/// Runs jobs of type <typeparamref name="TJob"/>. Resolved from a new DI
/// scope for every run, so it can use scoped services (DbContext,
/// repositories). A thrown exception schedules a retry; jobs may run more
/// than once (after a crash or a retry), so keep handlers idempotent.
/// </summary>
public interface IBackgroundJobHandler<in TJob> where TJob : IBackgroundJob
{
    Task ExecuteAsync(TJob job, CancellationToken cancellationToken);
}

/// <summary>Adds jobs to the persistent queue.</summary>
public interface IBackgroundJobQueue
{
    /// <summary>
    /// Queues <paramref name="job"/> to run as soon as a worker is free, or at
    /// <paramref name="runAt"/>. Returns the job id. The job is stored before
    /// this returns, so it survives a restart.
    /// </summary>
    Task<Guid> EnqueueAsync<TJob>(TJob job, DateTimeOffset? runAt = null, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob;

    /// <summary>Queues <paramref name="job"/> to run after <paramref name="delay"/>.</summary>
    Task<Guid> ScheduleAsync<TJob>(TJob job, TimeSpan delay, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
        => EnqueueAsync(job, DateTimeOffset.UtcNow.Add(delay), cancellationToken);
}
