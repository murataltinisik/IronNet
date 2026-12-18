namespace IronNet.Data.Outbox;

/// <summary>Bound from "IronNet:Services:Outbox".</summary>
public class OutboxOptions
{
    /// <summary>Messages taken per round.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>Pause between rounds when there was nothing to publish.</summary>
    public int PollingIntervalSeconds { get; set; } = 5;

    /// <summary>After this many failures a message is dead-lettered instead of retried.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>How long one processor owns the messages it took (must exceed the time a batch takes).</summary>
    public int LockSeconds { get; set; } = 60;

    /// <summary>Processed messages older than this are deleted. 0 keeps them.</summary>
    public int RetentionDays { get; set; } = 7;
}
