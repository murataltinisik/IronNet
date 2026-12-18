using System.Linq.Expressions;
using IronNet.Core.Entity;
using IronNet.Core.Pagination;
using IronNet.Core.Specifications;
using Microsoft.EntityFrameworkCore.Query;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Generic data access for one entity type. Soft-deleted rows are hidden by
/// the entity's global query filter unless <c>withDeleted</c> is true.
/// Nothing is written to the database until IUnitOfWork.SaveChangesAsync
/// (TransactionBehavior calls it for commands).
/// </summary>
public interface IAsyncRepository<TEntity, TId> where TEntity : Entity<TId> where TId : notnull
{
    public Task<bool> AnyAsync(
        bool withDeleted = false,
        bool enableTracking = true,
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default
    );

    public Task<int> CountAsync(
        bool withDeleted = false,
        bool enableTracking = true,
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Loads one entity by id. Tracked by default, so changes made to the
    /// returned entity are saved by the next SaveChanges; pass
    /// <c>enableTracking: false</c> for read-only use.
    /// </summary>
    public Task<TEntity?> GetByIdAsync(
        TId id,
        bool withDeleted = false,
        bool enableTracking = true,
        Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null,
        CancellationToken cancellationToken = default
    );

    public Task<TEntity?> GetSingleAsync(
        bool withDeleted = false,
        bool enableTracking = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null,
        CancellationToken cancellationToken = default
    );

    public Task<IEnumerable<TEntity>> GetAllAsync(
        bool withDeleted = false,
        bool enableTracking = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null,
        Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Same as <see cref="GetAllAsync"/> but returns only the columns the
    /// <paramref name="selector"/> reads (SQL SELECT of those columns), e.g.
    /// <c>x => new ProductListItem(x.Id, x.Name)</c>. Use it for lists and
    /// lookups: whole entities with every column are not loaded. Results are
    /// never tracked.
    /// </summary>
    public Task<List<TResult>> GetAllAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        bool withDeleted = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// One page of entities. Without <paramref name="orderBy"/> the rows are
    /// ordered by CreatedAt descending, then Id, so a page never shows
    /// different rows on two calls (SQL gives no order otherwise).
    /// </summary>
    public Task<Paginate<TEntity, TId>> PaginateAsync(
        int page,
        int size,
        bool withDeleted = false,
        bool enableTracking = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null,
        Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// One page projected through <paramref name="selector"/> (only the
    /// selected columns are read). Same default ordering as
    /// the entity overload of PaginateAsync.
    /// </summary>
    public Task<PaginateResponse<TResult>> PaginateAsync<TResult>(
        int page,
        int size,
        Expression<Func<TEntity, TResult>> selector,
        bool withDeleted = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null,
        CancellationToken cancellationToken = default
    );

    public Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TEntity>> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    public Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    public Task<TEntity> DeleteAsync(TEntity entity, bool isPermanent = false, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool isPermanent = false, CancellationToken cancellationToken = default);

    public Task<TEntity> RestoreAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TEntity>> RestoreRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft-deletes every row matching <paramref name="predicate"/> with a
    /// single UPDATE statement, without loading the rows. Runs immediately
    /// (not deferred to SaveChanges) but joins the current transaction, so
    /// inside a command it is still rolled back on failure. Change tracking,
    /// interceptors and [CacheRemove] keys based on single ids do not see
    /// these rows.
    /// </summary>
    /// <returns>The number of rows updated.</returns>
    public Task<int> BulkSoftDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes every row matching <paramref name="predicate"/>
    /// with a single DELETE statement (soft-deleted rows included), without
    /// loading them. Same immediacy rules as <see cref="BulkSoftDeleteAsync"/>.
    /// </summary>
    /// <returns>The number of rows deleted.</returns>
    public Task<int> BulkDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default);

    // Specification queries. Default implementations throw so that existing
    // custom repositories keep compiling; AsyncRepository implements them all.

    /// <summary>Every entity matching <paramref name="specification"/>, with its includes and order.</summary>
    public Task<List<TEntity>> ListAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    /// <summary>The first matching entity, or null.</summary>
    public Task<TEntity?> FirstOrDefaultAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    public Task<int> CountAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    public Task<bool> AnyAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    /// <summary>One page of the matching entities (default order: CreatedAt desc, then Id).</summary>
    public Task<Paginate<TEntity, TId>> PaginateAsync(Specification<TEntity> specification, int page, int size, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    /// <summary>One page of the matching entities projected with <paramref name="selector"/>.</summary>
    public Task<PaginateResponse<TResult>> PaginateAsync<TResult>(Specification<TEntity> specification, int page, int size, Expression<Func<TEntity, TResult>> selector, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support specifications.");

    /// <summary>
    /// One keyset (cursor) page: continues after <paramref name="cursor"/> with a WHERE
    /// on the sort keys instead of OFFSET. Without <paramref name="order"/>:
    /// CreatedAt descending, then Id descending.
    /// </summary>
    public Task<CursorPage<TEntity>> CursorPaginateAsync(string? cursor, int size, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support cursor paging.");

    /// <summary>One keyset page projected through <paramref name="selector"/>.</summary>
    public Task<CursorPage<TResult>> CursorPaginateAsync<TResult>(string? cursor, int size, Expression<Func<TEntity, TResult>> selector, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support cursor paging.");
}
