using IronNet.Core.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Testing;

/// <summary>A job a request queued, with its run time and whether a test already ran it.</summary>
public sealed class QueuedJob(Guid id, IBackgroundJob job, DateTimeOffset runAt)
{
    public Guid Id { get; } = id;
    public IBackgroundJob Job { get; } = job;
    public DateTimeOffset RunAt { get; } = runAt;
    public bool Executed { get; internal set; }
}

/// <summary>
/// Collects queued background jobs instead of storing them. Tests look at
/// <see cref="Jobs"/> or run the due ones with their real handlers through
/// <see cref="RunDueAsync"/>; together with <see cref="TestClock"/> this tests
/// delayed jobs without a worker.
/// </summary>
public sealed class TestJobQueue(TimeProvider time) : IBackgroundJobQueue
{
    private readonly List<QueuedJob> _jobs = [];
    private readonly object _lock = new();

    public IReadOnlyList<QueuedJob> Jobs
    {
        get { lock (_lock) return _jobs.ToArray(); }
    }

    /// <summary>The queued jobs of one type, e.g. Of&lt;SendInvoiceJob&gt;().</summary>
    public IEnumerable<TJob> Of<TJob>() where TJob : IBackgroundJob => Jobs.Select(j => j.Job).OfType<TJob>();

    public Task<Guid> EnqueueAsync<TJob>(TJob job, DateTimeOffset? runAt = null, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
    {
        var queued = new QueuedJob(Guid.NewGuid(), job, runAt ?? time.GetUtcNow());
        lock (_lock) _jobs.Add(queued);
        return Task.FromResult(queued.Id);
    }

    /// <summary>The delay counts from the test clock, so Clock.Advance(delay) makes the job due.</summary>
    public Task<Guid> ScheduleAsync<TJob>(TJob job, TimeSpan delay, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
        => EnqueueAsync(job, time.GetUtcNow().Add(delay), cancellationToken);

    /// <summary>
    /// Runs every job whose time has come and that has not run yet, each in its
    /// own scope like the real worker. Jobs queued by a running job are run in
    /// the same call when they are due. A failing handler's exception is thrown
    /// to the test (the real worker would retry it).
    /// </summary>
    /// <returns>How many jobs ran.</returns>
    public async Task<int> RunDueAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        int ran = 0;
        while (true)
        {
            QueuedJob? next;
            lock (_lock) next = _jobs.FirstOrDefault(j => !j.Executed && j.RunAt <= time.GetUtcNow());
            if (next is null) return ran;

            next.Executed = true;
            await using AsyncServiceScope scope = services.CreateAsyncScope();
            Type handlerType = typeof(IBackgroundJobHandler<>).MakeGenericType(next.Job.GetType());
            object handler = scope.ServiceProvider.GetService(handlerType)
                             ?? throw new InvalidOperationException($"No IBackgroundJobHandler<{next.Job.GetType().Name}> is registered.");

            var execute = handlerType.GetMethod(nameof(IBackgroundJobHandler<IBackgroundJob>.ExecuteAsync))!;
            await (Task)execute.Invoke(handler, [next.Job, cancellationToken])!;
            ran++;
        }
    }
}
