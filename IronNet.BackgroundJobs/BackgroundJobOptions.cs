using IronNet.Core.Options;
namespace IronNet.BackgroundJobs;

/// <summary>Bound from "IronNet:Services:BackgroundJobs".</summary>
public class BackgroundJobOptions : IValidatedOptions
{
    /// <summary>Jobs run at the same time per instance.</summary>
    public int WorkerCount { get; set; } = 4;

    /// <summary>Jobs claimed per round.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Pause between rounds when no job was due.</summary>
    public int PollingIntervalSeconds { get; set; } = 5;

    /// <summary>Failures before a job is dead-lettered.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>
    /// How long a worker owns a claimed job. Must exceed the longest job's
    /// duration: after it, another instance treats the job as abandoned and runs it.
    /// </summary>
    public int LockSeconds { get; set; } = 300;

    /// <summary>Completed jobs older than this are deleted. 0 keeps them.</summary>
    public int RetentionDays { get; set; } = 7;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(WorkerCount, 1, "WorkerCount")
        .AtLeast(BatchSize, 1, "BatchSize")
        .AtLeast(PollingIntervalSeconds, 1, "PollingIntervalSeconds")
        .AtLeast(MaxAttempts, 1, "MaxAttempts")
        .AtLeast(LockSeconds, 10, "LockSeconds");
}
