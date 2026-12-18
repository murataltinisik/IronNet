namespace IronNet.Core.Exceptions;

/// <summary>
/// The caller is not authenticated (no token, an invalid token, or an account that may no longer be used).
/// </summary>
public class UnauthenticatedException : SafeException
{
    public UnauthenticatedException(string message) : base(message) { }

    public override int StatusCode => 401;
}
