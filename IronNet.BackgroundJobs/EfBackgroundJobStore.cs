using Microsoft.EntityFrameworkCore;

namespace IronNet.BackgroundJobs;

/// <summary>
/// Stores jobs in the application's database (table "BackgroundJobs", map it
/// with <c>modelBuilder.ApplyIronNetBackgroundJobs()</c>). Durable and shared
/// by every API instance; claiming uses one UPDATE so two instances never
/// run the same job at the same time.
/// </summary>
public sealed class EfBackgroundJobStore<TContext>(TContext context) : IBackgroundJobStore where TContext : DbContext
{
    private DbSet<BackgroundJobRecord> Jobs => context.Set<BackgroundJobRecord>();

    private bool IsRelational => context.Database.IsRelational();

    public async Task<bool> AddAsync(BackgroundJobRecord job, CancellationToken cancellationToken)
    {
        if (await Jobs.AnyAsync(j => j.Id == job.Id, cancellationToken)) return false;

        Jobs.Add(job);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Another instance inserted the same id between the check and the insert.
            context.Entry(job).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<IReadOnlyList<BackgroundJobRecord>> ClaimDueAsync(int max, DateTime now, TimeSpan lockFor, CancellationToken cancellationToken)
    {
        Guid lockId = Guid.NewGuid();
        DateTime lockedUntil = now.Add(lockFor);

        IQueryable<BackgroundJobRecord> due = Jobs
            .Where(j => j.CompletedAt == null && j.DeadLetteredAt == null && j.RunAt <= now && (j.LockedUntil == null || j.LockedUntil < now))
            .OrderBy(j => j.RunAt)
            .Take(max);

        if (IsRelational)
        {
            await due.ExecuteUpdateAsync(s => s.SetProperty(j => j.LockId, lockId).SetProperty(j => j.LockedUntil, lockedUntil), cancellationToken);
        }
        else
        {
            foreach (var job in await due.ToListAsync(cancellationToken))
            {
                job.LockId = lockId;
                job.LockedUntil = lockedUntil;
            }
            await context.SaveChangesAsync(cancellationToken);
        }

        return await Jobs.AsNoTracking().Where(j => j.LockId == lockId).OrderBy(j => j.RunAt).ToListAsync(cancellationToken);
    }

    public async Task CompleteAsync(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        var job = await Jobs.FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
        if (job is null) return;

        job.CompletedAt = now;
        job.LockedUntil = null;
        job.LockId = null;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task FailAsync(Guid id, string error, DateTime? retryAt, DateTime now, CancellationToken cancellationToken)
    {
        var job = await Jobs.FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
        if (job is null) return;

        job.Attempts++;
        job.LastError = error.Length > 4000 ? error[..4000] : error;
        job.LockedUntil = null;
        job.LockId = null;
        if (retryAt is null) job.DeadLetteredAt = now;
        else job.RunAt = retryAt.Value;

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task CleanupAsync(DateTime completedBefore, CancellationToken cancellationToken)
    {
        if (!IsRelational) return;
        await Jobs.Where(j => j.CompletedAt != null && j.CompletedAt < completedBefore).ExecuteDeleteAsync(cancellationToken);
    }
}
