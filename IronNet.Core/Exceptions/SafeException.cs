namespace IronNet.Core.Exceptions;

/// <summary>
/// Base class for exceptions whose message is safe to show to the client
/// (it is already localized and reveals nothing internal). Anything that
/// does not derive from this type is reported to the client as a generic
/// "unexpected error" and its message is only logged.
/// </summary>
public class SafeException : Exception
{
    public SafeException(string message) : base(message) { }

    /// <summary>
    /// The HTTP status code ExceptionHandlingMiddleware answers with.
    /// Override it in a derived exception instead of adding a new case to
    /// the middleware, so applications can define their own status-carrying
    /// exceptions (e.g. 402, 423) without touching the framework.
    /// </summary>
    public virtual int StatusCode => 400;
}
