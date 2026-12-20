<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.BackgroundJobs

## Registration

- `IServiceCollection AddIronNetBackgroundJobs(this IServiceCollection services, IConfiguration? configuration, Action<BackgroundJobBuilder> configure)`: Adds the job queue (`IBackgroundJobQueue`) and the worker. services.AddIronNetBackgroundJobs(configuration, jobs => jobs .UseEntityFramework<AppDbContext>() .AddHandlersFromAssembly(typeof(Program).Assembly) .AddRecurring<CleanupJob>("cleanup", "0 3 * * *"));
- `ModelBuilder ApplyIronNetBackgroundJobs(this ModelBuilder modelBuilder)`: Maps the "BackgroundJobs" table for the EF Core store. Add a migration afterwards.

## `IBackgroundJobStore`

Where jobs are kept. IronNet ships an EF Core store (durable, shared by all instances) and an in-memory store (tests, single process). Implement it to put jobs somewhere else.

- `Task<bool> AddAsync(BackgroundJobRecord job, CancellationToken cancellationToken)`: Stores a job. Returns false when a job with the same id exists (used to queue a recurring occurrence only once).
- `Task<IReadOnlyList<BackgroundJobRecord>> ClaimDueAsync(int max, DateTime now, TimeSpan lockFor, CancellationToken cancellationToken)`: Locks and returns up to `max` due jobs; jobs locked by another worker are skipped.
- `Task CompleteAsync(Guid id, DateTime now, CancellationToken cancellationToken)`
- `Task FailAsync(Guid id, string error, DateTime? retryAt, DateTime now, CancellationToken cancellationToken)`: Records a failure; `retryAt` null dead-letters the job.
- `Task CleanupAsync(DateTime completedBefore, CancellationToken cancellationToken)`: Deletes completed jobs finished before `completedBefore`.
