using System.Linq.Expressions;
using IronNet.Core.Pagination;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Pagination;

public static class CursorPaginateMapper
{
    /// <summary>One keyset page of <paramref name="query"/> (filtered, not yet ordered).</summary>
    public static Task<CursorPage<T>> ToCursorPageAsync<T>(this IQueryable<T> query, KeysetOrder<T> order, string? cursor, int size, CancellationToken cancellationToken = default)
        => query.ToCursorPageAsync(order, cursor, size, x => x, cancellationToken);

    /// <summary>One keyset page projected with <paramref name="selector"/>; the keys are read alongside.</summary>
    public static async Task<CursorPage<TResult>> ToCursorPageAsync<T, TResult>(this IQueryable<T> query, KeysetOrder<T> order, string? cursor, int size, Expression<Func<T, TResult>> selector, CancellationToken cancellationToken = default)
    {
        if (size < 1) size = 20;

        // One extra row tells whether a next page exists without counting.
        var rows = await order.Apply(query, cursor).Select(order.WithKeys(selector)).Take(size + 1).ToListAsync(cancellationToken);
        bool more = rows.Count > size;
        if (more) rows.RemoveAt(size);

        return new CursorPage<TResult>
        {
            Items = rows.Select(r => r.Item).ToList(),
            Size = size,
            NextCursor = more ? order.Encode(rows[^1].Keys) : null
        };
    }
}
