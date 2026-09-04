using IronNet.Core.Entity;
using IronNet.Core.Pagination;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Pagination;

/// <summary>
/// Provides extension methods for transforming an <see cref="IQueryable{T}"/>
/// into a fully materialized, paginated result set.
/// <para>
/// This class bridges the gap between the persistence-agnostic
/// <see cref="Paginate{TEntity, TId}"/> model defined in the Core layer
/// and Entity Framework Core's query execution pipeline. It belongs to the
/// Data layer specifically because it depends on EF Core's asynchronous
/// LINQ operators (<see cref="EntityFrameworkQueryableExtensions"/>), which
/// the Core layer must remain free of.
/// </para>
/// </summary>
public static class PaginateMapper
{
    /// <summary>
    /// Executes the provided <paramref name="query"/> against the database
    /// and returns a single page of results, along with the metadata required
    /// to render pagination controls (total item count, total page count, etc.).
    /// </summary>
    /// <remarks>
    /// This method performs two round-trips to the database:
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///     A <c>COUNT</c> query via <see cref="EntityFrameworkQueryableExtensions.CountAsync{TSource}(IQueryable{TSource}, CancellationToken)"/>
    ///     to determine the total number of matching records, independent of paging.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     A <c>SELECT</c> query with <c>SKIP</c>/<c>TAKE</c> applied to retrieve only
    ///     the records belonging to the requested page.
    ///     </description>
    ///   </item>
    /// </list>
    /// Both operations are executed sequentially rather than in parallel, since
    /// <see cref="DbContext"/> instances are not thread-safe and cannot process
    /// concurrent queries on the same context.
    /// </remarks>
    /// <typeparam name="TEntity">
    /// The entity type being queried. Must derive from <see cref="Entity{TId}"/>
    /// to guarantee a compatible identifier shape with <see cref="Paginate{TEntity, TId}"/>.
    /// </typeparam>
    /// <typeparam name="TId">
    /// The type of the entity's unique identifier. Constrained to non-nullable
    /// types to match the identifier contract defined on <see cref="Entity{TId}"/>.
    /// </typeparam>
    /// <param name="query">
    /// The source query to paginate. This should typically be an unmaterialized
    /// <see cref="IQueryable{T}"/> (e.g. a <see cref="DbSet{TEntity}"/> or a filtered
    /// LINQ expression) so that filtering, sorting, and paging are all translated
    /// into a single SQL statement by the EF Core provider.
    /// </param>
    /// <param name="page">
    /// The 1-based index of the page to retrieve. Values less than 1 are
    /// automatically clamped to 1 to prevent invalid <c>SKIP</c> offsets.
    /// </param>
    /// <param name="size">
    /// The maximum number of items to include in the returned page.
    /// Values less than 1 are automatically clamped to a default of 20
    /// to prevent division-by-zero errors when computing <see cref="Paginate{TEntity, TId}.TotalPages"/>.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that propagates notification that database operations should be canceled.
    /// </param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, whose
    /// result contains a fully populated <see cref="Paginate{TEntity, TId}"/> instance
    /// with both the current page's data and its accompanying pagination metadata.
    /// </returns>
    /// <example>
    /// <code>
    /// var result = await _context.Products
    ///     .Where(p => p.IsActive)
    ///     .OrderBy(p => p.Name)
    ///     .ToPaginateAsync&lt;Product, Guid&gt;(page: 2, size: 10);
    /// </code>
    /// </example>
    public static async Task<Paginate<TEntity, TId>> ToPaginateAsync<TEntity, TId>(
        this IQueryable<TEntity> query,
        int page = 1,
        int size = 20,
        CancellationToken cancellationToken = default)
        where TEntity : Entity<TId>
        where TId : notnull
    {
        // Defensive clamping: guarantees callers can never trigger a negative
        // Skip() offset or a division-by-zero when TotalPages is calculated below.
        if (page < 1) page = 1;
        if (size < 1) size = 20;

        // First round-trip: count all matching records BEFORE paging is applied,
        // so TotalItems reflects the full result set rather than just this page.
        int totalItems = await query.CountAsync(cancellationToken);

        // Second round-trip: fetch only the slice of data belonging to the
        // requested page. Skip/Take are translated into OFFSET/FETCH (or
        // equivalent) at the SQL level, so only the necessary rows are transferred.
        List<TEntity> items = await query
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        // Guard against a meaningless "0 total pages become 1 page" artifact
        // when there are no matching records at all.
        int totalPages = totalItems == 0
            ? 0
            : (int)Math.Ceiling(totalItems / (double)size);

        return new Paginate<TEntity, TId>
        {
            Items = items,
            PageSize = size,
            PageIndex = page,
            TotalItems = totalItems,
            TotalPages = totalPages,
        };
    }
}