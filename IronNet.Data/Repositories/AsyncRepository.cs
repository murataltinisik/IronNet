using System.Linq.Expressions;
using IronNet.Core.Entity;
using IronNet.Core.Interfaces;
using IronNet.Core.Pagination;
using IronNet.Data.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace IronNet.Data.Repositories;

/// <summary>
/// Provides a generic, Entity Framework Core-backed implementation of
/// <see cref="IAsyncRepository{TEntity, TId}"/>. Supports query composition
/// (filtering, ordering, eager loading), soft-delete semantics, and pagination
/// out of the box, allowing consuming applications to bind this repository
/// to their own <see cref="DbContext"/> implementation.
/// </summary>
/// <typeparam name="TContext">
/// The application-specific <see cref="DbContext"/> type supplied by the consumer.
/// </typeparam>
/// <typeparam name="TEntity">The entity type managed by this repository.</typeparam>
/// <typeparam name="TId">The type of the entity's unique identifier.</typeparam>
public class AsyncRepository<TContext, TEntity, TId> : IAsyncRepository<TEntity, TId>
    where TContext : DbContext
    where TEntity : Entity<TId>
    where TId : notnull
{
    // The consumer-provided DbContext instance this repository operates against.
    private readonly TContext Context;

    public AsyncRepository(TContext context) => Context = context;

    /// <summary>
    /// Returns the base <see cref="IQueryable{T}"/> for <typeparamref name="TEntity"/>.
    /// Centralizing this call keeps all query-building methods consistent and
    /// makes it easy to inject cross-cutting query logic later if needed.
    /// </summary>
    protected IQueryable<TEntity> Query() => Context.Set<TEntity>();

    /// <summary>
    /// Determines whether any entity matches the given <paramref name="predicate"/>.
    /// </summary>
    public async Task<bool> AnyAsync(bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default)
    {
        // Start with the base queryable for this entity type
        IQueryable<TEntity> queryable = Query();

        // Disable change tracking when the caller only needs a read-only check,
        // reducing memory overhead since EF Core won't snapshot the entities
        if (!enableTracking) queryable = queryable.AsNoTracking();

        // Bypass any global query filters (e.g. soft-delete filter) if the
        // caller explicitly wants to include soft-deleted records
        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        // Apply the caller's filter expression, if provided
        if (predicate is not null) queryable = queryable.Where(predicate);

        // Translate to SQL EXISTS and execute
        return await queryable.AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Counts the number of entities matching the given <paramref name="predicate"/>.
    /// </summary>
    public async Task<int> CountAsync(bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Query();

        if (!enableTracking) queryable = queryable.AsNoTracking();

        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        if (predicate is not null) queryable = queryable.Where(predicate);

        // Translate to SQL COUNT and execute
        return await queryable.CountAsync(cancellationToken);
    }

    /// <summary>
    /// Retrieves a single entity by its unique identifier, optionally
    /// eager-loading related data via <paramref name="include"/>.
    /// </summary>
    public async Task<TEntity?> GetByIdAsync(TId id, bool withDeleted = false, bool enableTracking = false, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Query();

        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        // Filter down to the entity whose Id matches the requested identifier
        queryable = queryable.Where(x => x.Id.Equals(id));

        // Apply eager-loading (e.g. .Include(x => x.Orders)) if the caller supplied one
        if (include is not null) queryable = include(queryable);

        // SingleOrDefaultAsync enforces that at most one record matches the Id,
        // throwing if duplicates exist (which would indicate a data integrity issue)
        return await queryable.SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Retrieves a single entity matching the given <paramref name="predicate"/>.
    /// Throws if more than one entity matches.
    /// </summary>
    public async Task<TEntity?> GetSingleAsync(bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Query();

        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        if (!enableTracking) queryable = queryable.AsNoTracking();

        if (predicate is not null) queryable = queryable.Where(predicate);

        if (include is not null) queryable = include(queryable);

        return await queryable.SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Retrieves all entities matching the given <paramref name="predicate"/>,
    /// with optional ordering and eager loading.
    /// </summary>
    public async Task<IEnumerable<TEntity>> GetAllAsync(bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Query();

        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        if (!enableTracking) queryable = queryable.AsNoTracking();

        // Apply ordering before filtering/including so the final SQL
        // statement composes correctly regardless of call order
        if (orderBy is not null) queryable = orderBy(queryable);

        if (predicate is not null) queryable = queryable.Where(predicate);

        if (include is not null) queryable = include(queryable);

        // Materialize the full result set into memory
        return await queryable.ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Retrieves a single page of entities matching the given <paramref name="predicate"/>,
    /// along with pagination metadata (total count, total pages, etc.).
    /// </summary>
    public async Task<Paginate<TEntity, TId>> PaginateAsync(int page, int size, bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)
    {
        IQueryable<TEntity> queryable = Query();

        if (withDeleted) queryable = queryable.IgnoreQueryFilters();

        if (!enableTracking) queryable = queryable.AsNoTracking();

        if (predicate is not null) queryable = queryable.Where(predicate);

        if (orderBy is not null) queryable = orderBy(queryable);

        if (include is not null) queryable = include(queryable);

        // ToPaginateAsync extension method defined in IronNet.Data.Pagination
        return await queryable.ToPaginateAsync<TEntity, TId>(page, size, cancellationToken);
    }

    /// <summary>
    /// Stages a new entity for insertion. Call <see cref="IUnitOfWork.SaveChangesAsync"/>
    /// to persist the change to the underlying data store.
    /// </summary>
    public async Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        entity.CreatedAt = DateTime.UtcNow;
        entity.UpdatedAt = DateTime.UtcNow;
        
        // Track the entity as "Added" in the change tracker
        await Context.AddAsync(entity, cancellationToken);

        return entity;
    }

    /// <summary>
    /// Stages a collection of new entities for insertion, stamping their
    /// audit timestamps before tracking.
    /// </summary>
    public async Task<IEnumerable<TEntity>> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        // Stamp creation/update timestamps up front, since bulk inserts
        // bypass any per-entity logic that might otherwise handle this
        foreach (TEntity entity in entities)
        {
            entity.CreatedAt = DateTime.UtcNow;
            entity.UpdatedAt = DateTime.UtcNow;
        }

        await Context.AddRangeAsync(entities, cancellationToken);

        return entities;
    }

    /// <summary>
    /// Stages an existing entity for update, refreshing its <c>UpdatedAt</c> timestamp.
    /// </summary>
    public async Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        // Refresh the audit timestamp to reflect this modification
        entity.UpdatedAt = DateTime.UtcNow;

        // Mark the entity as "Modified" in the change tracker
        Context.Update(entity);

        return entity;
    }

    /// <summary>
    /// Stages a collection of existing entities for update, refreshing
    /// each entity's <c>UpdatedAt</c> timestamp.
    /// </summary>
    public async Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        foreach (TEntity entity in entities) entity.UpdatedAt = DateTime.UtcNow;

        // NOTE: DbContext.UpdateRange does not accept a CancellationToken overload;
        // the token is intentionally not passed here.
        Context.UpdateRange(entities);

        return entities;
    }

    /// <summary>
    /// Deletes an entity. By default this performs a soft delete
    /// (flagging <c>IsDeleted</c> and stamping <c>DeletedAt</c>) so the record
    /// remains recoverable. Pass <paramref name="isPermanent"/> as <c>true</c>
    /// to physically remove the row instead.
    /// </summary>
    public Task<TEntity> DeleteAsync(TEntity entity, bool isPermanent = false, CancellationToken cancellationToken = default)
    {
        if (isPermanent)
        {
            // Physically remove the row from the data store
            Context.Remove(entity);
        }
        else
        {
            // Soft delete: flag the entity rather than removing it,
            // preserving historical data for auditing/recovery purposes
            entity.IsDeleted = true;
            entity.DeletedAt = DateTime.UtcNow;
            Context.Update(entity);
        }

        return Task.FromResult(entity);
    }

    /// <summary>
    /// Deletes a collection of entities, applying the same soft/hard delete
    /// semantics as <see cref="DeleteAsync"/> to each one.
    /// </summary>
    public Task<IEnumerable<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool isPermanent = false, CancellationToken cancellationToken = default)
    {
        if (isPermanent)
        {
            Context.RemoveRange(entities);
        }
        else
        {
            foreach (TEntity entity in entities)
            {
                entity.IsDeleted = true;
                entity.DeletedAt = DateTime.UtcNow;
            }

            // NOTE: DbContext.UpdateRange does not accept a CancellationToken overload
            Context.UpdateRange(entities);
        }

        return Task.FromResult(entities);
    }

    /// <summary>
    /// Reverses a previous soft delete, clearing the <c>IsDeleted</c> flag
    /// and <c>DeletedAt</c> timestamp so the entity becomes visible again.
    /// </summary>
    public Task<TEntity> RestoreAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        entity.IsDeleted = false;
        entity.DeletedAt = null;
        Context.Update(entity);

        return Task.FromResult(entity);
    }

    /// <summary>
    /// Reverses a previous soft delete for a collection of entities.
    /// </summary>
    public Task<IEnumerable<TEntity>> RestoreRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        foreach (TEntity entity in entities)
        {
            entity.IsDeleted = false;
            entity.DeletedAt = null;
        }

        // NOTE: DbContext.UpdateRange does not accept a CancellationToken overload
        Context.UpdateRange(entities);

        return Task.FromResult(entities);
    }
}