namespace IronNet.Core.Querying;

/// <summary>
/// A list query that accepts client-side filtering and sorting:
/// <c>?filter=status eq 'Active' and price gt 100&amp;sort=-createdAt,name</c>.
/// Apply both with <c>QueryFields&lt;T&gt;</c> (Filter/Sort) or the
/// repository's PaginateAsync(predicate, orderBy).
/// </summary>
public interface IFilterableRequest
{
    /// <summary>Filter expression; null or empty = no filter.</summary>
    string? Filter { get; }

    /// <summary>Comma-separated fields, "-" prefix for descending; null = default order.</summary>
    string? Sort { get; }
}
