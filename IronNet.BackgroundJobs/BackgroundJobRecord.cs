namespace IronNet.BackgroundJobs;

/// <summary>A stored job (table "BackgroundJobs").</summary>
public class BackgroundJobRecord
{
    public Guid Id { get; set; }

    /// <summary>The job's CLR type ("Namespace.Type, Assembly").</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The job serialized as JSON.</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    /// <summary>Earliest run time (UTC); moved forward after each failure.</summary>
    public DateTime RunAt { get; set; }

    public int Attempts { get; set; }

    public DateTime? CompletedAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>Set when MaxAttempts was reached; set it back to null to run the job again.</summary>
    public DateTime? DeadLetteredAt { get; set; }

    /// <summary>A worker owns the job until this time; after a crash the job becomes due again.</summary>
    public DateTime? LockedUntil { get; set; }

    public Guid? LockId { get; set; }
}
