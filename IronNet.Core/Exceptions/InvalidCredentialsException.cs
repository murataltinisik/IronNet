namespace IronNet.Core.Exceptions;

public class InvalidCredentialsException : SafeException
{
    public InvalidCredentialsException(string message) : base(message)
    {
    }
}