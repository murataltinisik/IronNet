using Hangfire;
using IronNet.Core.Jobs;

namespace IronNet.BackgroundJobs.Hangfire;

/// <summary>
/// <see cref="IBackgroundJobQueue"/> on Hangfire. Handlers stay IronNet's
/// <see cref="IBackgroundJobHandler{TJob}"/>, so an application can move
/// between the built-in worker and Hangfire without touching its code.
/// </summary>
public sealed class HangfireJobQueue(IBackgroundJobClient client, TimeProvider time) : IBackgroundJobQueue
{
    public Task<Guid> EnqueueAsync<TJob>(TJob job, DateTimeOffset? runAt = null, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
    {
        ArgumentNullException.ThrowIfNull(job);
        cancellationToken.ThrowIfCancellationRequested();

        // IronNet ids are GUIDs; Hangfire's are strings. The GUID travels with
        // the job so logs and traces of both sides can be matched.
        var id = Guid.NewGuid();
        if (runAt is { } at && at > time.GetUtcNow())
            client.Schedule<HangfireJobRunner<TJob>>(runner => runner.RunAsync(id, job, CancellationToken.None), at);
        else
            client.Enqueue<HangfireJobRunner<TJob>>(runner => runner.RunAsync(id, job, CancellationToken.None));

        return Task.FromResult(id);
    }

    /// <summary>Delay counted on the injected clock, like the built-in queue.</summary>
    public Task<Guid> ScheduleAsync<TJob>(TJob job, TimeSpan delay, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
        => EnqueueAsync(job, time.GetUtcNow().Add(delay), cancellationToken);
}
