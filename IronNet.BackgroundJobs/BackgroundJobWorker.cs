using IronNet.Core.Diagnostics;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using IronNet.Core.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.BackgroundJobs;

/// <summary>
/// Runs due jobs and queues recurring ones. Every round it queues the
/// recurring occurrences that came due since the last round, claims a batch
/// and runs it with up to WorkerCount jobs in parallel, each in its own DI
/// scope. A failure is retried after 2^attempts × 10 seconds (capped at
/// 6 hours) and dead-lettered after MaxAttempts.
/// </summary>
public sealed class BackgroundJobWorker : BackgroundService
{
    private static readonly ConcurrentDictionary<Type, Func<object, object, CancellationToken, Task>> Invokers = new();

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly BackgroundJobOptions _options;
    private readonly IReadOnlyList<RecurringJob> _recurring;
    private readonly TimeProvider _time;
    private readonly ILogger<BackgroundJobWorker> _logger;
    private DateTime _lastScheduleCheck;

    public BackgroundJobWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<BackgroundJobOptions> options,
        IEnumerable<RecurringJob> recurring,
        TimeProvider time,
        ILogger<BackgroundJobWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _recurring = recurring.ToList();
        _time = time;
        _logger = logger;
        // Occurrences missed while the app was down are not caught up.
        _lastScheduleCheck = time.GetUtcNow().UtcDateTime;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int ran = 0;
            try
            {
                await ScheduleRecurringAsync(stoppingToken);
                ran = await RunDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Background job round failed");
            }

            if (ran < _options.BatchSize)
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.PollingIntervalSeconds)), _time, stoppingToken).ContinueWith(_ => { });
        }
    }

    /// <summary>Queues every recurring occurrence between the previous check and now.</summary>
    public async Task ScheduleRecurringAsync(CancellationToken cancellationToken)
    {
        if (_recurring.Count == 0) return;

        DateTime now = _time.GetUtcNow().UtcDateTime;
        await using var scope = _scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IBackgroundJobStore>();

        foreach (var recurring in _recurring)
        {
            DateTime? next = recurring.Schedule.GetNextOccurrence(_lastScheduleCheck, recurring.TimeZone);
            while (next is { } occurrence && occurrence <= now)
            {
                var record = BackgroundJobQueue.Create(recurring.Factory(), recurring.OccurrenceId(occurrence), occurrence, now);
                await store.AddAsync(record, cancellationToken);
                next = recurring.Schedule.GetNextOccurrence(occurrence, recurring.TimeZone);
            }
        }

        _lastScheduleCheck = now;
    }

    /// <summary>Claims and runs one batch; returns how many jobs ran.</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;
        IReadOnlyList<BackgroundJobRecord> batch;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IBackgroundJobStore>();
            batch = await store.ClaimDueAsync(Math.Max(1, _options.BatchSize), now, TimeSpan.FromSeconds(Math.Max(1, _options.LockSeconds)), cancellationToken);

            if (_options.RetentionDays > 0)
                await store.CleanupAsync(now.AddDays(-_options.RetentionDays), cancellationToken);
        }

        await Parallel.ForEachAsync(batch,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _options.WorkerCount), CancellationToken = cancellationToken },
            async (record, ct) => await RunAsync(record, ct));

        return batch.Count;
    }

    private async Task RunAsync(BackgroundJobRecord record, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IBackgroundJobStore>();
        string jobName = JobName(record.Type);
        using var activity = IronNetTelemetry.ActivitySource.StartActivity($"job {jobName}");
        activity?.SetTag("job.id", record.Id);
        activity?.SetTag("job.attempt", record.Attempts + 1);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        string outcome = "succeeded";

        try
        {
            (Type jobType, IBackgroundJob job) = Deserialize(record);
            Type handlerType = typeof(IBackgroundJobHandler<>).MakeGenericType(jobType);
            object handler = scope.ServiceProvider.GetService(handlerType)
                             ?? throw new InvalidOperationException($"No IBackgroundJobHandler<{jobType.Name}> is registered.");

            await Invoker(jobType)(handler, job, cancellationToken);
            await store.CompleteAsync(record.Id, _time.GetUtcNow().UtcDateTime, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            int attempts = record.Attempts + 1;
            DateTime now = _time.GetUtcNow().UtcDateTime;
            DateTime? retryAt = attempts >= _options.MaxAttempts ? null : now.Add(Backoff(attempts));
            outcome = retryAt is null ? "dead_lettered" : "failed";
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, exception.GetType().Name);
            activity?.AddException(exception);

            if (retryAt is null)
                _logger.LogError(exception, "Background job {JobId} ({Type}) was dead-lettered after {Attempts} attempts", record.Id, record.Type, attempts);
            else
                _logger.LogWarning(exception, "Background job {JobId} ({Type}) failed, retry at {RetryAt}", record.Id, record.Type, retryAt);

            await store.FailAsync(record.Id, exception.ToString(), retryAt, now, CancellationToken.None);
        }
        finally
        {
            var job = new KeyValuePair<string, object?>("job", jobName);
            IronNetTelemetry.Jobs.Add(1, job, new KeyValuePair<string, object?>("outcome", outcome));
            IronNetTelemetry.JobDuration.Record(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds, job, new KeyValuePair<string, object?>("outcome", outcome));
        }
    }

    /// <summary>"Ns.SendMailJob, Assembly" → "SendMailJob": a short, low-cardinality metric tag.</summary>
    private static string JobName(string type)
    {
        string name = type.Split(',')[0];
        return name[(name.LastIndexOfAny(['.', '+']) + 1)..];
    }

    public static TimeSpan Backoff(int attempts)
        => TimeSpan.FromSeconds(Math.Min(6 * 3600, 10 * Math.Pow(2, Math.Clamp(attempts - 1, 0, 12))));

    private static (Type, IBackgroundJob) Deserialize(BackgroundJobRecord record)
    {
        Type type = Type.GetType(record.Type, throwOnError: false)
                    ?? throw new InvalidOperationException($"Job type '{record.Type}' could not be loaded.");

        // Only job types: a tampered row must not instantiate arbitrary classes.
        if (!typeof(IBackgroundJob).IsAssignableFrom(type))
            throw new InvalidOperationException($"'{record.Type}' is not an IBackgroundJob.");

        var job = (IBackgroundJob?)JsonSerializer.Deserialize(record.Payload, type, BackgroundJobQueue.Json)
                  ?? throw new InvalidOperationException($"Job {record.Id} has an empty payload.");
        return (type, job);
    }

    private static Func<object, object, CancellationToken, Task> Invoker(Type jobType)
        => Invokers.GetOrAdd(jobType, static t => (Func<object, object, CancellationToken, Task>)typeof(BackgroundJobWorker)
            .GetMethod(nameof(CreateInvoker), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(t)
            .Invoke(null, null)!);

    private static Func<object, object, CancellationToken, Task> CreateInvoker<TJob>() where TJob : IBackgroundJob
        => (handler, job, ct) => ((IBackgroundJobHandler<TJob>)handler).ExecuteAsync((TJob)job, ct);
}
