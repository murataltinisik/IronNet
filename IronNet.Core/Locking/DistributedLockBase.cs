using System.Security.Cryptography;

namespace IronNet.Core.Locking;

/// <summary>
/// The parts every store shares: waiting with jittered retries, the owner token, and renewing
/// the lock in the background at a third of its lifetime. A store implements four atomic
/// primitives; release and extend must act only when the stored token is still ours, or an
/// expired holder would delete or prolong the next holder's lock.
/// </summary>
public abstract class DistributedLockBase : IDistributedLock
{
    private static readonly TimeSpan MinimumLifetime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromMilliseconds(250);

    protected DistributedLockBase(TimeProvider? time = null) => Time = time ?? TimeProvider.System;

    protected TimeProvider Time { get; }

    /// <summary>Stores the token unless the key exists (SET NX PX).</summary>
    protected abstract Task<bool> TryTakeAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken);

    /// <summary>Deletes the key when it still holds the token.</summary>
    protected abstract Task ReleaseAsync(string name, string token);

    /// <summary>Resets the lifetime when the key still holds the token.</summary>
    protected abstract Task<bool> ExtendAsync(string name, string token, TimeSpan lifetime, CancellationToken cancellationToken);

    /// <summary>The next fencing number for the name.</summary>
    protected abstract Task<long> NextFenceAsync(string name, CancellationToken cancellationToken);

    public async Task<ILockHandle?> TryAcquireAsync(string name, TimeSpan lifetime, TimeSpan wait = default, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (lifetime < MinimumLifetime) throw new ArgumentOutOfRangeException(nameof(lifetime), "A lock lives at least one second.");

        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var deadline = Time.GetUtcNow() + (wait < TimeSpan.Zero ? TimeSpan.Zero : wait);
        var delay = TimeSpan.FromMilliseconds(20);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await TryTakeAsync(name, token, lifetime, cancellationToken))
            {
                long fence = await NextFenceAsync(name, cancellationToken);
                return new Handle(this, name, token, lifetime, fence);
            }

            var left = deadline - Time.GetUtcNow();
            if (left <= TimeSpan.Zero) return null;

            // Jitter keeps waiting callers from retrying in lock-step against the same key.
            var pause = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * (0.5 + Random.Shared.NextDouble()));
            await Task.Delay(pause < left ? pause : left, Time, cancellationToken);
            delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, MaximumRetryDelay.TotalMilliseconds));
        }
    }

    private sealed class Handle : ILockHandle
    {
        private readonly DistributedLockBase _owner;
        private readonly string _token;
        private readonly TimeSpan _lifetime;
        private readonly CancellationTokenSource _lost = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _renewal;
        private int _disposed;

        public Handle(DistributedLockBase owner, string name, string token, TimeSpan lifetime, long fence)
        {
            _owner = owner;
            Name = name;
            _token = token;
            _lifetime = lifetime;
            FencingToken = fence;
            _renewal = RenewAsync();
        }

        public string Name { get; }
        public long FencingToken { get; }
        public CancellationToken Lost => _lost.Token;

        public async Task<bool> ExtendAsync(CancellationToken cancellationToken = default)
        {
            bool held = await _owner.ExtendAsync(Name, _token, _lifetime, cancellationToken);
            if (!held) _lost.Cancel();
            return held;
        }

        private async Task RenewAsync()
        {
            var period = TimeSpan.FromTicks(_lifetime.Ticks / 3);
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    await Task.Delay(period, _owner.Time, _stop.Token);
                    bool held;
                    try { held = await _owner.ExtendAsync(Name, _token, _lifetime, _stop.Token); }
                    catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
                    // The store is unreachable: try again next period, while the lifetime lasts.
                    catch { continue; }
                    if (!held) { _lost.Cancel(); return; }
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            _stop.Cancel();
            await _renewal;
            try { await _owner.ReleaseAsync(Name, _token); }
            // Unreachable store: the lock expires on its own after its lifetime.
            catch { }
            _stop.Dispose();
            _lost.Dispose();
        }
    }
}
