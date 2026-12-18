using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Jobs;

namespace IronNet.BackgroundJobs;

/// <summary>A job queued on a cron schedule (see <c>AddRecurring</c>).</summary>
public sealed class RecurringJob
{
    public required string Name { get; init; }
    public required CronExpression Schedule { get; init; }
    public required Func<IBackgroundJob> Factory { get; init; }
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Utc;

    /// <summary>
    /// The same id for the same job and occurrence on every instance, so when
    /// several instances schedule the 03:00 run, the store keeps only one.
    /// </summary>
    public Guid OccurrenceId(DateTime occurrenceUtc)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{Name}|{occurrenceUtc:O}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
