using System.Collections.Concurrent;

namespace IronNet.BackgroundJobs;

/// <summary>
/// Keeps jobs in process memory: jobs are lost on restart and not shared
/// between instances. For tests and single-instance tools only.
/// </summary>
public sealed class InMemoryBackgroundJobStore : IBackgroundJobStore
{
    private readonly ConcurrentDictionary<Guid, BackgroundJobRecord> _jobs = new();
    private readonly Lock _claimLock = new();

    /// <summary>All stored jobs, for inspection in tests.</summary>
    public IReadOnlyCollection<BackgroundJobRecord> Jobs => _jobs.Values.ToList();

    public Task<bool> AddAsync(BackgroundJobRecord job, CancellationToken cancellationToken)
        => Task.FromResult(_jobs.TryAdd(job.Id, job));

    public Task<IReadOnlyList<BackgroundJobRecord>> ClaimDueAsync(int max, DateTime now, TimeSpan lockFor, CancellationToken cancellationToken)
    {
        lock (_claimLock)
        {
            Guid lockId = Guid.NewGuid();
            var due = _jobs.Values
                .Where(j => j.CompletedAt is null && j.DeadLetteredAt is null && j.RunAt <= now && (j.LockedUntil is null || j.LockedUntil < now))
                .OrderBy(j => j.RunAt)
                .Take(max)
                .ToList();

            foreach (var job in due)
            {
                job.LockId = lockId;
                job.LockedUntil = now.Add(lockFor);
            }

            return Task.FromResult<IReadOnlyList<BackgroundJobRecord>>(due);
        }
    }

    public Task CompleteAsync(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            job.CompletedAt = now;
            job.LockedUntil = null;
            job.LockId = null;
        }
        return Task.CompletedTask;
    }

    public Task FailAsync(Guid id, string error, DateTime? retryAt, DateTime now, CancellationToken cancellationToken)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            job.Attempts++;
            job.LastError = error;
            job.LockedUntil = null;
            job.LockId = null;
            if (retryAt is null) job.DeadLetteredAt = now;
            else job.RunAt = retryAt.Value;
        }
        return Task.CompletedTask;
    }

    public Task CleanupAsync(DateTime completedBefore, CancellationToken cancellationToken)
    {
        foreach (var job in _jobs.Values.Where(j => j.CompletedAt < completedBefore))
            _jobs.TryRemove(job.Id, out _);
        return Task.CompletedTask;
    }
}
