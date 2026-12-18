namespace IronNet.Core.Exceptions;

/// <summary>
/// The caller is authenticated but lacks the role or permission the request requires.
/// </summary>
public class ForbiddenException : SafeException
{
    public ForbiddenException(string message) : base(message) { }

    public override int StatusCode => 403;
}
