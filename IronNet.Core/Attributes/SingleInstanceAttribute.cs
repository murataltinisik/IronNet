namespace IronNet.Core.Attributes;

/// <summary>
/// Lets only one request with the same key run at a time, across every instance
/// (SingleInstanceBehavior, IDistributedLock). The lock is held until the transaction
/// has committed. A second request waits up to <see cref="WaitSeconds"/>, then gets 409
/// ("Exceptions.Lock.Busy").
/// <code>
/// [SingleInstance("orders:{OrderId}")]
/// public class ChargeOrderCommand : ICommand&lt;ChargeResult&gt; { public Guid OrderId { get; set; } }
/// </code>
/// Unlike [Idempotent], the second request is not answered with the first one's response:
/// it runs after the first, or is refused.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class SingleInstanceAttribute : Attribute
{
    /// <param name="key">"{Property}" placeholders are filled from the request; empty: one lock
    /// for the request type.</param>
    public SingleInstanceAttribute(string key = "")
    {
        Key = key;
    }

    public string Key { get; }

    /// <summary>How long a second request waits for the lock. Default 0: refused at once.</summary>
    public int WaitSeconds { get; set; }

    /// <summary>The lock's lifetime if the process dies; renewed while the request runs.</summary>
    public int LifetimeSeconds { get; set; } = 30;

    /// <summary>Scopes the key to the current user (one at a time per user, not globally).</summary>
    public bool PerUser { get; set; }
}
