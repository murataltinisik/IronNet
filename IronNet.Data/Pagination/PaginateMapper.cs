using IronNet.Core.Entity;
using IronNet.Core.Pagination;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Pagination;

public static class PaginateMapper
{
    /// <summary>
    /// Runs COUNT and one page query. Page below 1 becomes 1, size below 1
    /// becomes 20. Order the query first, otherwise the database may return
    /// rows in a different order for every page.
    /// </summary>
    public static async Task<Paginate<TEntity, TId>> ToPaginateAsync<TEntity, TId>(
        this IQueryable<TEntity> query,
        int page = 1,
        int size = 20,
        CancellationToken cancellationToken = default)
        where TEntity : Entity<TId>
        where TId : notnull
    {
        var (items, normalizedPage, normalizedSize, totalItems, totalPages) = await PageAsync(query, page, size, cancellationToken);

        return new Paginate<TEntity, TId>
        {
            Items = items,
            PageSize = normalizedSize,
            PageIndex = normalizedPage,
            TotalItems = totalItems,
            TotalPages = totalPages,
        };
    }

    /// <summary>Same as <see cref="ToPaginateAsync{TEntity, TId}"/> for projected (non-entity) results.</summary>
    public static async Task<PaginateResponse<TResult>> ToPaginateResponseAsync<TResult>(
        this IQueryable<TResult> query,
        int page = 1,
        int size = 20,
        CancellationToken cancellationToken = default)
    {
        var (items, normalizedPage, normalizedSize, totalItems, totalPages) = await PageAsync(query, page, size, cancellationToken);

        return new PaginateResponse<TResult>
        {
            Items = items,
            PageSize = normalizedSize,
            PageIndex = normalizedPage,
            TotalItems = totalItems,
            TotalPages = totalPages,
        };
    }

    private static async Task<(List<T> Items, int Page, int Size, int TotalItems, int TotalPages)> PageAsync<T>(
        IQueryable<T> query, int page, int size, CancellationToken cancellationToken)
    {
        if (page < 1) page = 1;
        if (size < 1) size = 20;

        int totalItems = await query.CountAsync(cancellationToken);

        List<T> items = await query
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        int totalPages = totalItems == 0
            ? 0
            : (int)Math.Ceiling(totalItems / (double)size);

        return (items, page, size, totalItems, totalPages);
    }
}
