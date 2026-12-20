using IronNet.Core.Options;

namespace IronNet.Data.Sagas;

/// <summary>Bound from "IronNet:Services:Sagas".</summary>
public class SagaOptions : IValidatedOptions
{
    /// <summary>Sagas taken per round.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Pause between rounds when nothing was due.</summary>
    public int PollingIntervalSeconds { get; set; } = 2;

    /// <summary>Attempts of a step that sets no Retry(...) before the saga is compensated.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Attempts of a compensation before the saga is marked Failed for a person to handle.</summary>
    public int MaxCompensationAttempts { get; set; } = 10;

    /// <summary>How long one runner owns the sagas it took (must exceed the time a round takes).</summary>
    public int LockSeconds { get; set; } = 120;

    /// <summary>Completed and compensated sagas older than this are deleted. 0 keeps them.</summary>
    public int RetentionDays { get; set; } = 30;

    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(BatchSize, 1, "BatchSize")
        .AtLeast(PollingIntervalSeconds, 1, "PollingIntervalSeconds")
        .AtLeast(MaxAttempts, 1, "MaxAttempts")
        .AtLeast(MaxCompensationAttempts, 1, "MaxCompensationAttempts")
        .AtLeast(LockSeconds, 10, "LockSeconds");
}
