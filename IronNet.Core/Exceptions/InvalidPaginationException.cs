namespace IronNet.Core.Exceptions;

/// <summary>
/// The requested page or page size is below 1. Thrown by
/// PaginationGuardBehavior before the request reaches the database.
/// </summary>
public class InvalidPaginationException : SafeException
{
    public InvalidPaginationException(string message) : base(message) { }
}
