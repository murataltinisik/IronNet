namespace IronNet.Data.Outbox;

/// <summary>
/// One domain event waiting to be published (table "OutboxMessages"). It is
/// written in the same transaction as the entity change that raised it, so
/// an event exists exactly when the change was committed — the event can no
/// longer be lost after a commit, or sent for a change that was rolled back.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; }

    /// <summary>The event's CLR type ("Namespace.Type, Assembly"), used to deserialize it.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The event serialized as JSON.</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>When the event was raised (UTC). Messages are published oldest first.</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>Set when the event was published successfully; processed rows are deleted after the retention period.</summary>
    public DateTime? ProcessedAt { get; set; }

    /// <summary>Failed publish attempts so far.</summary>
    public int Attempts { get; set; }

    /// <summary>Earliest time of the next attempt; grows exponentially after each failure.</summary>
    public DateTime NextAttemptAt { get; set; }

    /// <summary>The last failure's message, for diagnosing stuck events.</summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Set when MaxAttempts was reached: the message is no longer retried and
    /// waits for someone to fix the cause and reset it (set to null).
    /// </summary>
    public DateTime? DeadLetteredAt { get; set; }

    /// <summary>
    /// A processor instance owns the message until this time. With several
    /// API instances running, this keeps two of them from publishing the
    /// same message at the same time.
    /// </summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>The id of the processor run that holds the lock.</summary>
    public Guid? LockId { get; set; }
}
