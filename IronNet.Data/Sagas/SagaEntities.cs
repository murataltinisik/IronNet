using IronNet.Core.Sagas;

namespace IronNet.Data.Sagas;

/// <summary>A running or finished saga ("Sagas" table).</summary>
public class SagaInstance
{
    public Guid Id { get; set; }

    /// <summary>The saga class's full name.</summary>
    public string Type { get; set; } = string.Empty;
    public string? CorrelationKey { get; set; }
    public SagaStatus Status { get; set; }

    /// <summary>The step to run (Running/Waiting) or to compensate (Compensating).</summary>
    public int StepIndex { get; set; }

    /// <summary>Failed attempts of the current step or compensation.</summary>
    public int Attempts { get; set; }
    public string Data { get; set; } = "{}";
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }

    /// <summary>When the current WaitFor step began; its timeout counts from here.</summary>
    public DateTime? WaitingSince { get; set; }
    public DateTime? CompletedAt { get; set; }
    public Guid? LockId { get; set; }
    public DateTime? LockedUntil { get; set; }
}

/// <summary>A signal for a WaitFor step ("SagaSignals" table). Rows are only inserted by
/// SignalAsync, so a signal never conflicts with the runner saving the saga.</summary>
public class SagaSignal
{
    public Guid Id { get; set; }
    public Guid SagaId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Payload { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
}
