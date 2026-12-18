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

    /// <summary>
    /// Runs <paramref name="operation"/> inside one database transaction and
    /// saves the pending changes before committing. Every SaveChanges the
    /// operation makes itself is part of the same transaction, so a handler
    /// that saves twice (e.g. to get a generated id) is still all-or-nothing:
    /// if anything throws, everything is rolled back.
    /// <para>
    /// The EF implementation runs through the provider's execution strategy,
    /// so it also works with EnableRetryOnFailure; on a transient failure the
    /// whole operation is executed again with a clean change tracker.
    /// The default body (for custom implementations) only runs the operation
    /// and saves, without a transaction.
    /// </para>
    /// </summary>
    async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)
    {
        TResult result = await operation(cancellationToken);
        await SaveChangesAsync(cancellationToken);
        return result;
    }
}
