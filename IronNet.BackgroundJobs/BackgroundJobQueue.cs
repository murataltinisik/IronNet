using System.Text.Json;
using IronNet.Core.Jobs;

namespace IronNet.BackgroundJobs;

/// <summary>Default <see cref="IBackgroundJobQueue"/>: serializes the job and stores it.</summary>
public sealed class BackgroundJobQueue(IBackgroundJobStore store, TimeProvider time) : IBackgroundJobQueue
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> EnqueueAsync<TJob>(TJob job, DateTimeOffset? runAt = null, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
    {
        var record = Create(job, Guid.NewGuid(), runAt?.UtcDateTime, time.GetUtcNow().UtcDateTime);
        await store.AddAsync(record, cancellationToken);
        return record.Id;
    }

    /// <summary>Delay measured on the injected clock, not the interface default's system clock.</summary>
    public Task<Guid> ScheduleAsync<TJob>(TJob job, TimeSpan delay, CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob
        => EnqueueAsync(job, time.GetUtcNow().Add(delay), cancellationToken);

    internal static BackgroundJobRecord Create(IBackgroundJob job, Guid id, DateTime? runAt, DateTime now)
    {
        Type type = job.GetType();
        return new BackgroundJobRecord
        {
            Id = id,
            // Without the assembly version, so jobs survive a redeploy.
            Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Payload = JsonSerializer.Serialize(job, type, Json),
            CreatedAt = now,
            RunAt = runAt ?? now
        };
    }
}
