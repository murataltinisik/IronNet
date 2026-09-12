namespace IronNet.Core.Exceptions;

public class RateLimitExceededException : SafeException
{
    public RateLimitExceededException(string message) : base(message) {}
}