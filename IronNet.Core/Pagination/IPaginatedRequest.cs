namespace IronNet.Core.Pagination;

/// <summary>
/// The contract PaginationGuardBehavior checks: a request that asks for one
/// page of a list. Implement it directly on records or on requests that
/// already have a base class; otherwise derive from <see cref="IPaginatedRequest"/>.
/// </summary>
public interface IPagedRequest
{
    /// <summary>1-based page number.</summary>
    int Page { get; }

    /// <summary>Items per page; capped by PaginationOptions.MaxPageSize.</summary>
    int Size { get; }
}

/// <summary>
/// Base class for paginated queries (Page + Size).
/// <para>
/// Despite the "I" prefix this is a class, not an interface: the name is kept
/// because generated code and existing projects derive from it
/// (<c>class GetPaginateXQuery : IPaginatedRequest, IRequest&lt;...&gt;</c>).
/// New code that cannot inherit a class can implement <see cref="IPagedRequest"/>.
/// </para>
/// </summary>
public class IPaginatedRequest : IPagedRequest
{
    public int Page { get; set; }
    public int Size { get; set; }
}
