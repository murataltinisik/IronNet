namespace IronNet.Core.Exceptions;

/// <summary>
/// Thrown when a paginated request asks for more items per page than the
/// allowed maximum. Derives from SafeException, so its message is shown
/// to the client as-is and it maps to 400 Bad Request — the client sent
/// an invalid value, nothing went wrong on the server.
/// </summary>
public class PageSizeExceededException : SafeException
{
    public PageSizeExceededException(string message) : base(message) { }
}