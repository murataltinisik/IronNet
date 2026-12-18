using System.Linq.Expressions;
using IronNet.Core.Entity;
using IronNet.Core.Interfaces;
using IronNet.Core.Pagination;
using IronNet.Data.Pagination;
using IronNet.Core.Specifications;
using IronNet.Data.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace IronNet.Data.Repositories;

/// <summary>
/// Provides a generic, Entity Framework Core-backed implementation of
/// <see cref="IAsyncRepository{TEntity, TId}"/>. Derive a repository per
/// entity from it; add entity-specific queries in the derived class using
/// <see cref="Query"/> and <see cref="Context"/>.
/// </summary>
public class AsyncRepository<TContext, TEntity, TId> : IAsyncRepository<TEntity, TId>
    where TContext : DbContext
    where TEntity : Entity<TId>
    where TId : notnull
{
    /// <summary>The DbContext; protected so derived repositories can write custom queries.</summary>
    protected readonly TContext Context;

    public AsyncRepository(TContext context) => Context = context;

    /// <summary>The entity's DbSet as a query root (global query filters apply).</summary>
    protected IQueryable<TEntity> Query() => Context.Set<TEntity>();

    public async Task<bool> AnyAsync(bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, predicate);
        return await queryable.AnyAsync(cancellationToken);
    }

    public async Task<int> CountAsync(bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, predicate);
        return await queryable.CountAsync(cancellationToken);
    }

    public async Task<TEntity?> GetByIdAsync(TId id, bool withDeleted = false, bool enableTracking = true, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, x => x.Id.Equals(id));

        if (include is not null) queryable = include(queryable);

        // SingleOrDefault: two rows with one id would be a data integrity bug worth surfacing.
        return await queryable.SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<TEntity?> GetSingleAsync(bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, predicate);

        if (include is not null) queryable = include(queryable);

        return await queryable.SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IEnumerable<TEntity>> GetAllAsync(bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, predicate);

        if (orderBy is not null) queryable = orderBy(queryable);

        if (include is not null) queryable = include(queryable);

        return await queryable.ToListAsync(cancellationToken);
    }

    public async Task<List<TResult>> GetAllAsync<TResult>(Expression<Func<TEntity, TResult>> selector, bool withDeleted = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking: false, predicate);

        if (orderBy is not null) queryable = orderBy(queryable);

        return await queryable.Select(selector).ToListAsync(cancellationToken);
    }

    public async Task<Paginate<TEntity, TId>> PaginateAsync(int page, int size, bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking, predicate);

        queryable = orderBy is not null ? orderBy(queryable) : DefaultOrder(queryable);

        if (include is not null) queryable = include(queryable);

        return await queryable.ToPaginateAsync<TEntity, TId>(page, size, cancellationToken);
    }

    public async Task<PaginateResponse<TResult>> PaginateAsync<TResult>(int page, int size, Expression<Func<TEntity, TResult>> selector, bool withDeleted = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking: false, predicate);

        queryable = orderBy is not null ? orderBy(queryable) : DefaultOrder(queryable);

        return await queryable.Select(selector).ToPaginateResponseAsync(page, size, cancellationToken);
    }

    public Task<CursorPage<TEntity>> CursorPaginateAsync(string? cursor, int size, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Prepare(withDeleted, enableTracking: false, predicate);
        if (include is not null) queryable = include(queryable);
        return queryable.ToCursorPageAsync(order ?? NewestFirst, cursor, size, cancellationToken);
    }

    public Task<CursorPage<TResult>> CursorPaginateAsync<TResult>(string? cursor, int size, Expression<Func<TEntity, TResult>> selector, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, CancellationToken cancellationToken = default)
        => Prepare(withDeleted, enableTracking: false, predicate).ToCursorPageAsync(order ?? NewestFirst, cursor, size, selector, cancellationToken);

    /// <summary>The keyset version of the default order.</summary>
    protected static readonly KeysetOrder<TEntity> NewestFirst = new KeysetOrder<TEntity>().Descending(e => e.CreatedAt).Descending(e => e.Id);

    /// <summary>
    /// Stages a new entity for insertion. Call <see cref="IUnitOfWork.SaveChangesAsync"/>
    /// to persist the change to the underlying data store.
    /// </summary>
    public async Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        entity.CreatedAt = DateTime.UtcNow;
        entity.UpdatedAt = DateTime.UtcNow;

        await Context.AddAsync(entity, cancellationToken);

        return entity;
    }

    public async Task<IEnumerable<TEntity>> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        // Materialized once: a lazy sequence (e.g. a Select) would create new
        // objects on every enumeration, so the stamped ones would not be the
        // tracked ones and the returned ones would not have their ids.
        List<TEntity> list = entities.ToList();
        DateTime now = DateTime.UtcNow;

        foreach (TEntity entity in list)
        {
            entity.CreatedAt = now;
            entity.UpdatedAt = now;
        }

        await Context.AddRangeAsync(list, cancellationToken);

        return list;
    }

    public Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        entity.UpdatedAt = DateTime.UtcNow;

        Context.Update(entity);

        return Task.FromResult(entity);
    }

    public Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        List<TEntity> list = entities.ToList();
        foreach (TEntity entity in list) entity.UpdatedAt = DateTime.UtcNow;

        Context.UpdateRange(list);

        return Task.FromResult<IEnumerable<TEntity>>(list);
    }

    /// <summary>
    /// Soft delete (default) sets IsDeleted/DeletedAt; the row stays and is
    /// hidden by the query filter. <paramref name="isPermanent"/> removes it.
    /// Soft delete does not cascade to child rows: delete or soft-delete
    /// dependent entities explicitly (BulkSoftDeleteAsync is cheap for that).
    /// </summary>
    public Task<TEntity> DeleteAsync(TEntity entity, bool isPermanent = false, CancellationToken cancellationToken = default)
    {
        if (isPermanent)
        {
            Context.Remove(entity);
        }
        else
        {
            entity.IsDeleted = true;
            entity.DeletedAt = DateTime.UtcNow;
            Context.Update(entity);
        }

        return Task.FromResult(entity);
    }

    public Task<IEnumerable<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool isPermanent = false, CancellationToken cancellationToken = default)
    {
        List<TEntity> list = entities.ToList();

        if (isPermanent)
        {
            Context.RemoveRange(list);
        }
        else
        {
            foreach (TEntity entity in list)
            {
                entity.IsDeleted = true;
                entity.DeletedAt = DateTime.UtcNow;
            }

            Context.UpdateRange(list);
        }

        return Task.FromResult<IEnumerable<TEntity>>(list);
    }

    public Task<TEntity> RestoreAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        entity.IsDeleted = false;
        entity.DeletedAt = null;
        Context.Update(entity);

        return Task.FromResult(entity);
    }

    public Task<IEnumerable<TEntity>> RestoreRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        List<TEntity> list = entities.ToList();

        foreach (TEntity entity in list)
        {
            entity.IsDeleted = false;
            entity.DeletedAt = null;
        }

        Context.UpdateRange(list);

        return Task.FromResult<IEnumerable<TEntity>>(list);
    }

    public async Task<int> BulkSoftDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default)
    {
        DateTime now = DateTime.UtcNow;

        return await Query()
            .Where(predicate)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsDeleted, true)
                .SetProperty(x => x.DeletedAt, now)
                .SetProperty(x => x.UpdatedAt, now), cancellationToken);
    }

    public async Task<int> BulkDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default)
    {
        return await Query()
            .WithDeleted(Context)
            .Where(predicate)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public Task<List<TEntity>> ListAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => Apply(specification, ordered: false).ToListAsync(cancellationToken);

    public Task<TEntity?> FirstOrDefaultAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => Apply(specification, ordered: false).FirstOrDefaultAsync(cancellationToken);

    public Task<int> CountAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => Prepare(specification.IncludeDeleted, enableTracking: false, specification.Criteria).CountAsync(cancellationToken);

    public Task<bool> AnyAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)
        => Prepare(specification.IncludeDeleted, enableTracking: false, specification.Criteria).AnyAsync(cancellationToken);

    public Task<Paginate<TEntity, TId>> PaginateAsync(Specification<TEntity> specification, int page, int size, CancellationToken cancellationToken = default)
        => Apply(specification, ordered: true).ToPaginateAsync<TEntity, TId>(page, size, cancellationToken);

    public Task<PaginateResponse<TResult>> PaginateAsync<TResult>(Specification<TEntity> specification, int page, int size, Expression<Func<TEntity, TResult>> selector, CancellationToken cancellationToken = default)
        => Apply(specification, ordered: true).Select(selector).ToPaginateResponseAsync(page, size, cancellationToken);

    /// <summary>
    /// The query a specification describes. <paramref name="ordered"/> forces
    /// a stable default order, which paging needs.
    /// </summary>
    protected IQueryable<TEntity> Apply(Specification<TEntity> specification, bool ordered)
    {
        IQueryable<TEntity> queryable = Prepare(specification.IncludeDeleted, specification.AsTracking, specification.Criteria);

        foreach (var include in specification.Includes) queryable = include(queryable);

        if (specification.Order is not null) queryable = specification.Order(queryable);
        else if (ordered) queryable = DefaultOrder(queryable);

        // Includes of collections with paging: split queries avoid row explosion.
        if (specification.Includes.Count > 0 && Context.Database.IsRelational()) queryable = queryable.AsSplitQuery();

        return queryable;
    }

    private IQueryable<TEntity> Prepare(bool withDeleted, bool enableTracking, Expression<Func<TEntity, bool>>? predicate)
    {
        IQueryable<TEntity> queryable = Query();

        // Lifts soft delete only: the tenant filter must stay.
        if (withDeleted) queryable = queryable.WithDeleted(Context);

        if (!enableTracking) queryable = queryable.AsNoTracking();

        if (predicate is not null) queryable = queryable.Where(predicate);

        return queryable;
    }

    /// <summary>
    /// Newest first, then Id as a tie-breaker: rows created in the same
    /// instant must still have a fixed order, or a row can appear on two pages.
    /// </summary>
    private static IOrderedQueryable<TEntity> DefaultOrder(IQueryable<TEntity> queryable)
        => queryable.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
}
