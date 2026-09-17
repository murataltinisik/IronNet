namespace IronNet.Core.Exceptions;

public class SafeException : Exception
{
    public SafeException(string message) : base(message) { }
}