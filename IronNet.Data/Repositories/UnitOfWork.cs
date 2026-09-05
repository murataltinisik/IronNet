using IronNet.Core.Entity;
using IronNet.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Repositories;

/// <summary>
/// Default Entity Framework Core-backed implementation of <see cref="IUnitOfWork"/>.
/// Wraps a single <typeparamref name="TContext"/> instance, whose built-in
/// change tracker guarantees that all changes made across repositories sharing
/// this context are committed atomically when <see cref="SaveChangesAsync"/> is called.
/// </summary>
/// <typeparam name="TContext">
/// The application-specific <see cref="DbContext"/> type supplied by the consumer.
/// </typeparam>
public class UnitOfWork<TContext> : IUnitOfWork where TContext : DbContext
{
    // Tracks whether Dispose has already run, preventing redundant
    // or unsafe disposal if called more than once.
    private bool _disposed;

    // The underlying database context this unit of work coordinates.
    private readonly TContext Context;

    public UnitOfWork(TContext context) => Context = context;

    /// <summary>
    /// Releases the underlying <see cref="DbContext"/> and its associated
    /// database connection. Safe to call multiple times.
    /// </summary>
    public void Dispose()
    {
        // Guard against double disposal, e.g. if called both explicitly
        // and via a using block
        if (_disposed) return;

        // Release the database connection back to the connection pool
        Context.Dispose();
        _disposed = true;

        // Skip finalization since cleanup has already been handled here,
        // avoiding unnecessary work by the garbage collector
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Persists all pending changes tracked by the underlying context
    /// to the database in a single transaction.
    /// </summary>
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => await Context.SaveChangesAsync(cancellationToken: cancellationToken);
}