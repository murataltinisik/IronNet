namespace IronNet.Core.Exceptions;

/// <summary>
/// The caller sent too many requests and must wait before trying again.
/// </summary>
public class RateLimitExceededException : SafeException
{
    public RateLimitExceededException(string message) : base(message) { }

    public override int StatusCode => 429;
}
