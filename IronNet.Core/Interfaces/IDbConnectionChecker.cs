namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for checking whether the database is reachable.
/// </summary>
public interface IDbConnectionChecker
{
    /// <summary>
    /// Sends a lightweight ping to the database and returns <c>true</c>
    /// if a response is received; otherwise <c>false</c>.
    /// </summary>
    Task<bool> CheckAsync(CancellationToken cancellationToken = default);
}