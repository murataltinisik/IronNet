using IronNet.Core.Entity;

namespace IronNet.Core.Pagination;

public class PaginateResponse<TEntity>
{
    public int PageIndex { get; set; }
    public int PageSize { get; set; }
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
    public bool HasPrev => PageIndex > 1;
    public bool HasNext => PageIndex < TotalPages;
    public bool IsFirstPage => PageIndex == 1;
    public bool IsLastPage => PageIndex == TotalPages;
    public IEnumerable<TEntity> Items { get; set; } = [];
}