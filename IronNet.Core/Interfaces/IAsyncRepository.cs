using System.Linq.Expressions;
using IronNet.Core.Entity;
using IronNet.Core.Pagination;
using Microsoft.EntityFrameworkCore.Query;

namespace IronNet.Core.Interfaces;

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

    public Task<TEntity?> GetAsync(
        TId id, 
        bool withDeleted = false,
        bool enableTracking = false,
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

    public Task<Paginate<TEntity, TId>> PaginateAsync(
        bool withDeleted = false,
        bool enableTracking = false,
        Expression<Func<TEntity, bool>>? predicate = null,
        Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null,
        Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, 
        CancellationToken cancellationToken = default
    );
    
    public Task AddAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
    
    public Task UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
    
    public Task DeleteAsync(TEntity entity, bool isPermanent = false, CancellationToken cancellationToken = default);
    public Task DeleteRangeAsync(IEnumerable<TEntity> entities, bool isPermanent = false, CancellationToken cancellationToken = default);
    
    public Task RestoreAsync(TEntity entity, CancellationToken cancellationToken = default);
    public Task RestoreRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
}