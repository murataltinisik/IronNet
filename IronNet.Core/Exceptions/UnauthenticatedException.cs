namespace IronNet.Core.Exceptions;

public class UnauthenticatedException : SafeException
{
    public UnauthenticatedException(string message) : base(message)
    {
    }
}