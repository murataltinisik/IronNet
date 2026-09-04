using IronNet.Core.Entity;

namespace IronNet.Core.Pagination;

/// <summary>
/// Represents a paginated result set for a collection of entities.
/// Encapsulates pagination metadata (current page, page size, total counts)
/// alongside the actual data for the requested page, allowing consumers
/// to build paging controls without additional queries.
/// </summary>
/// <typeparam name="TEntity">The entity type contained in the result set.</typeparam>
/// <typeparam name="TId">The type of the entity's unique identifier.</typeparam>
public class Paginate<TEntity, TId>
    where TEntity : Entity<TId>
    where TId : notnull
{
    /// <summary>
    /// Gets or sets the current page number (1-based).
    /// For example, a value of 1 represents the first page.
    /// </summary>
    public int PageIndex { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of items that can be contained
    /// within a single page.
    /// </summary>
    public int PageSize { get; set; }

    /// <summary>
    /// Gets or sets the total number of items available across all pages,
    /// regardless of the current page or page size.
    /// </summary>
    public int TotalItems { get; set; }

    /// <summary>
    /// Gets or sets the total number of pages required to contain
    /// all items, based on <see cref="TotalItems"/> and <see cref="PageSize"/>.
    /// </summary>
    public int TotalPages { get; set; }

    /// <summary>
    /// Gets a value indicating whether a previous page is available.
    /// Returns <c>true</c> if <see cref="PageIndex"/> is greater than 1.
    /// </summary>
    public bool HasPrev => PageIndex > 1;

    /// <summary>
    /// Gets a value indicating whether a next page is available.
    /// Returns <c>true</c> if <see cref="PageIndex"/> is less than <see cref="TotalPages"/>.
    /// </summary>
    public bool HasNext => PageIndex < TotalPages;

    /// <summary>
    /// Gets a value indicating whether the current page is the first page
    /// in the result set.
    /// </summary>
    public bool IsFirstPage => PageIndex == 1;

    /// <summary>
    /// Gets a value indicating whether the current page is the last page
    /// in the result set.
    /// </summary>
    public bool IsLastPage => PageIndex == TotalPages;

    /// <summary>
    /// Gets or sets the collection of entities belonging to the current page.
    /// Defaults to an empty collection to avoid null-reference checks
    /// on the consumer side.
    /// </summary>
    public IEnumerable<TEntity> Items { get; set; } = [];
}