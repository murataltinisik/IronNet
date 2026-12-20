namespace IronNet.Core.Locking;

/// <summary>
/// A lock shared by every instance of the application (Redis), or by one process
/// (memory, for development and tests). Use it where two requests or two servers
/// must not run the same thing at once: decreasing stock, charging an order,
/// a nightly job.
/// <code>
/// await using var handle = await locks.AcquireAsync($"orders:{id}", TimeSpan.FromSeconds(30));
/// // ... the handle renews itself while the work runs; handle.Lost fires if it cannot.
/// </code>
/// </summary>
public interface IDistributedLock
{
    /// <summary>
    /// Takes the lock named <paramref name="name"/>, waiting up to <paramref name="wait"/>
    /// (zero: one attempt). Returns null when another holder keeps it. <paramref name="lifetime"/>
    /// is how long the lock lives if this process dies; the handle renews it while it is held,
    /// so the work may take longer.
    /// </summary>
    Task<ILockHandle?> TryAcquireAsync(string name, TimeSpan lifetime, TimeSpan wait = default, CancellationToken cancellationToken = default);
}

/// <summary>A held lock. Dispose it to release; only this holder's lock is released.</summary>
public interface ILockHandle : IAsyncDisposable
{
    string Name { get; }

    /// <summary>
    /// A number that grows with every acquisition of this name. Store it with the data the
    /// lock protects and refuse writes with a smaller one: a holder that paused (GC, network)
    /// past its lifetime can then no longer overwrite the work of the next holder.
    /// </summary>
    long FencingToken { get; }

    /// <summary>Cancelled when the lock could not be renewed and may be held by someone else.</summary>
    CancellationToken Lost { get; }

    /// <summary>Extends the lock now; false when it is no longer held.</summary>
    Task<bool> ExtendAsync(CancellationToken cancellationToken = default);
}

public static class DistributedLockExtensions
{
    /// <summary>
    /// Takes the lock or throws <see cref="LockNotAcquiredException"/> (409) when it is still
    /// held after <paramref name="wait"/>.
    /// </summary>
    public static async Task<ILockHandle> AcquireAsync(this IDistributedLock locks, string name, TimeSpan lifetime,
        TimeSpan wait = default, CancellationToken cancellationToken = default)
        => await locks.TryAcquireAsync(name, lifetime, wait, cancellationToken)
           ?? throw new LockNotAcquiredException(name);

    /// <summary>
    /// Runs <paramref name="work"/> under the lock. The token passed to it is cancelled when the
    /// caller cancels or the lock is lost.
    /// </summary>
    public static async Task<T> RunExclusiveAsync<T>(this IDistributedLock locks, string name, TimeSpan lifetime,
        Func<CancellationToken, Task<T>> work, TimeSpan wait = default, CancellationToken cancellationToken = default)
    {
        await using var handle = await locks.AcquireAsync(name, lifetime, wait, cancellationToken);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, handle.Lost);
        return await work(linked.Token);
    }
}
