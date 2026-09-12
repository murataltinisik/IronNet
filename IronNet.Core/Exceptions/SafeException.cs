namespace IronNet.Core.Exceptions;

public class SafeException : Exception
{
    protected SafeException(string message) : base(message) { }
}