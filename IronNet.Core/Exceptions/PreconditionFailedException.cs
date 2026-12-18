namespace IronNet.Core.Exceptions;

/// <summary>
/// The client's If-Match names a version of the resource that is no longer
/// current: someone else changed it since the client read it. Answered with 412.
/// </summary>
public class PreconditionFailedException : SafeException
{
    public PreconditionFailedException(string message) : base(message) { }

    public override int StatusCode => 412;
}

/// <summary>
/// The change must name the version it edits (If-Match) and the request did
/// not. Answered with 428, so lost updates cannot happen by omission.
/// </summary>
public class PreconditionRequiredException : SafeException
{
    public PreconditionRequiredException(string message) : base(message) { }

    public override int StatusCode => 428;
}
