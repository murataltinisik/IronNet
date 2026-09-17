namespace IronNet.Core.Exceptions;

public class ForbiddenException : SafeException
{
    public ForbiddenException(string message) : base(message)
    {
    }
}