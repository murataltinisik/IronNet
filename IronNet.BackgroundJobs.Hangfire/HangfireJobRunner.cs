using System.Diagnostics;
using IronNet.Core.Diagnostics;
using IronNet.Core.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.BackgroundJobs.Hangfire;

/// <summary>
/// The method Hangfire calls: runs the IronNet handler of <typeparamref name="TJob"/>
/// in its own scope and records the same telemetry as the built-in worker.
/// Exceptions go back to Hangfire, whose retry filter decides what happens next.
/// </summary>
public sealed class HangfireJobRunner<TJob>(IServiceScopeFactory scopes) where TJob : IBackgroundJob
{
    /// <param name="id">IronNet's id of the job (Guid.Empty for recurring occurrences).</param>
    /// <param name="job">The job, serialized by Hangfire.</param>
    /// <param name="cancellationToken">Replaced by Hangfire with its shutdown token.</param>
    public async Task RunAsync(Guid id, TJob job, CancellationToken cancellationToken)
    {
        string name = typeof(TJob).Name;
        using var activity = IronNetTelemetry.ActivitySource.StartActivity($"job {name}");
        activity?.SetTag("job.id", id);
        long started = Stopwatch.GetTimestamp();
        string outcome = "succeeded";

        try
        {
            // A scope of our own: Hangfire's activator may not create one
            // (it does with Hangfire.AspNetCore, not with the default activator).
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetService<IBackgroundJobHandler<TJob>>()
                          ?? throw new InvalidOperationException($"No IBackgroundJobHandler<{name}> is registered.");
            await handler.ExecuteAsync(job, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            outcome = "failed";
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            activity?.AddException(exception);
            throw;
        }
        finally
        {
            var tag = new KeyValuePair<string, object?>("job", name);
            IronNetTelemetry.Jobs.Add(1, tag, new KeyValuePair<string, object?>("outcome", outcome));
            IronNetTelemetry.JobDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tag, new KeyValuePair<string, object?>("outcome", outcome));
        }
    }
}
