namespace IronNet.Core.Exceptions;

/// <summary>
/// The request conflicts with the current state of the resource: a unique
/// value is already taken, the same idempotent request is still running,
/// or the record was changed by someone else since it was read
/// (optimistic concurrency). Answered with 409.
/// </summary>
public class ConflictException : SafeException
{
    public ConflictException(string message) : base(message) { }

    public override int StatusCode => 409;
}
