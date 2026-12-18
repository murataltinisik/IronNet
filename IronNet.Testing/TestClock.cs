namespace IronNet.Testing;

/// <summary>
/// A TimeProvider that only moves when told to. IronNet's memory cache,
/// background jobs, two-factor codes, webhooks and the outbox read the time
/// from TimeProvider, so expiry and schedules can be tested without waiting.
/// Timers are not simulated: code that awaits Task.Delay still waits for real.
/// </summary>
public sealed class TestClock(DateTimeOffset? start = null) : TimeProvider
{
    private readonly object _lock = new();
    private DateTimeOffset _now = start ?? new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock) return _now;
    }

    /// <summary>Moves the clock forward (a negative value is refused: time does not go back).</summary>
    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        lock (_lock) _now += by;
    }

    /// <summary>Sets the clock to an exact moment, e.g. just before a cron occurrence.</summary>
    public void Set(DateTimeOffset now)
    {
        lock (_lock) _now = now.ToUniversalTime();
    }
}
