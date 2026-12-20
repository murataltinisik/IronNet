using IronNet.Core.Exceptions;

namespace IronNet.Core.Locking;

/// <summary>Another holder keeps the lock (409). The message is replaced by
/// "Exceptions.Lock.Busy" when the pipeline translates it.</summary>
public class LockNotAcquiredException : ConflictException
{
    public LockNotAcquiredException(string name, string? message = null)
        : base(message ?? "The same operation is already running. Try again shortly.")
    {
        LockName = name;
    }

    public string LockName { get; }
}
