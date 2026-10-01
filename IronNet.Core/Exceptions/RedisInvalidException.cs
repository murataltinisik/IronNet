namespace IronNet.Core.Exceptions;

public class RedisInvalidException : SafeException
{
    public RedisInvalidException(string message) : base(message)
    {
    }
}