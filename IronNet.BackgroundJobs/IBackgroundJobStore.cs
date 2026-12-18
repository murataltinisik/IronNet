namespace IronNet.BackgroundJobs;

/// <summary>
/// Where jobs are kept. IronNet ships an EF Core store (durable, shared by
/// all instances) and an in-memory store (tests, single process). Implement
/// it to put jobs somewhere else.
/// </summary>
public interface IBackgroundJobStore
{
    /// <summary>Stores a job. Returns false when a job with the same id exists (used to queue a recurring occurrence only once).</summary>
    Task<bool> AddAsync(BackgroundJobRecord job, CancellationToken cancellationToken);

    /// <summary>Locks and returns up to <paramref name="max"/> due jobs; jobs locked by another worker are skipped.</summary>
    Task<IReadOnlyList<BackgroundJobRecord>> ClaimDueAsync(int max, DateTime now, TimeSpan lockFor, CancellationToken cancellationToken);

    Task CompleteAsync(Guid id, DateTime now, CancellationToken cancellationToken);

    /// <summary>Records a failure; <paramref name="retryAt"/> null dead-letters the job.</summary>
    Task FailAsync(Guid id, string error, DateTime? retryAt, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes completed jobs finished before <paramref name="completedBefore"/>.</summary>
    Task CleanupAsync(DateTime completedBefore, CancellationToken cancellationToken);
}
