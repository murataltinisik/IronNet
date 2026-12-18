namespace IronNet.Core.Exceptions;

/// <summary>
/// The requested resource does not exist (or the caller may not know that
/// it exists). Answered with 404 instead of the generic 400, so clients can
/// tell "wrong input" apart from "nothing there".
/// </summary>
public class NotFoundException : SafeException
{
    public NotFoundException(string message) : base(message) { }

    public override int StatusCode => 404;
}
