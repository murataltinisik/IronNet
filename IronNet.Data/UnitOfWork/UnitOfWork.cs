using IronNet.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.UnitOfWork;

public class UnitOfWork<TContext> : IUnitOfWork where TContext : DbContext
{
    private const string InMemoryProvider = "Microsoft.EntityFrameworkCore.InMemory";

    private readonly TContext Context;

    public UnitOfWork(TContext context) => Context = context;

    /// <summary>
    /// Intentionally does nothing: the DbContext belongs to the DI container,
    /// which disposes it at the end of the scope. Disposing it here broke any
    /// repository still using the same context afterwards.
    /// </summary>
    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => await Context.SaveChangesAsync(cancellationToken: cancellationToken);

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)
    {
        // Already inside a transaction (nested command, or the caller opened
        // one): join it instead of failing on a second BeginTransaction.
        // The in-memory provider has no transactions at all.
        if (Context.Database.CurrentTransaction is not null || Context.Database.ProviderName == InMemoryProvider)
        {
            TResult result = await operation(cancellationToken);
            await Context.SaveChangesAsync(cancellationToken);
            return result;
        }

        var strategy = Context.Database.CreateExecutionStrategy();
        bool firstAttempt = true;

        return await strategy.ExecuteAsync(async ct =>
        {
            // A retry starts again from scratch: entities staged by the failed
            // attempt must not be inserted twice.
            if (!firstAttempt) Context.ChangeTracker.Clear();
            firstAttempt = false;

            await using var transaction = await Context.Database.BeginTransactionAsync(ct);

            TResult result = await operation(ct);
            await Context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return result;
        }, cancellationToken);
    }
}
