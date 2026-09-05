using IronNet.Core.Entity;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Coordinates the work of multiple repositories by committing all
/// pending changes within a single atomic transaction.
/// </summary>
public interface IUnitOfWork : IDisposable
{
    /// <summary>
    /// Persists all pending changes tracked across repositories
    /// to the underlying data store.
    /// </summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}