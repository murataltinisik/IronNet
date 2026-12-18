using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Exceptions;

namespace IronNet.Core.Pagination;

/// <summary>A request paged by cursor: <see cref="Cursor"/> is the previous page's NextCursor (empty for the first page).</summary>
public interface ICursorPagedRequest
{
    string? Cursor { get; }
    int Size { get; }
}

public class CursorPaginatedRequest : ICursorPagedRequest
{
    public string? Cursor { get; set; }
    public int Size { get; set; } = 20;
}

/// <summary>One page of a keyset (cursor) query. There is no total: counting is what keyset paging avoids.</summary>
public class CursorPage<T>
{
    public IReadOnlyList<T> Items { get; set; } = [];
    public int Size { get; set; }
    /// <summary>Pass back as the cursor for the next page; <c>null</c> on the last page.</summary>
    public string? NextCursor { get; set; }
    public bool HasMore => NextCursor is not null;
}

/// <summary>A page row together with the key values its cursor is made of.</summary>
public sealed class KeysetRow<TResult>(TResult item, object?[] keys)
{
    public TResult Item { get; } = item;
    public object?[] Keys { get; } = keys;
}

/// <summary>
/// Sort keys of a keyset query. Pages continue "after the last row" with a
/// WHERE on these keys instead of OFFSET, so deep pages cost the same as the
/// first one and rows inserted meanwhile do not shift the pages.
/// <para>
/// The last key must be unique (usually Id) so that every row has a distinct
/// position. Key columns must not be null: SQL comparisons with NULL are
/// never true and such rows would be skipped.
/// </para>
/// <code>
/// var order = new KeysetOrder&lt;Order&gt;().Descending(o =&gt; o.CreatedAt).Descending(o =&gt; o.Id);
/// var page = await _orders.CursorPaginateAsync(order, request.Cursor, request.Size);
/// </code>
/// </summary>
public sealed class KeysetOrder<T>
{
    private sealed record Key(LambdaExpression Selector, Type Type, bool Descending);

    private readonly List<Key> _keys = [];
    private string? _signature;

    public int Count => _keys.Count;

    public KeysetOrder<T> Ascending<TKey>(Expression<Func<T, TKey>> key) => Add(key, typeof(TKey), false);
    public KeysetOrder<T> Descending<TKey>(Expression<Func<T, TKey>> key) => Add(key, typeof(TKey), true);

    internal KeysetOrder<T> Add(LambdaExpression key, Type type, bool descending)
    {
        if (Nullable.GetUnderlyingType(type) is not null)
            throw new ArgumentException($"Keyset key '{key}' is nullable; NULL rows would be skipped. Use a non-null column or a coalesced value.");
        if (!type.IsEnum && !typeof(IComparable).IsAssignableFrom(type))
            throw new ArgumentException($"Keyset key '{key}' of type {type.Name} cannot be compared.");

        _keys.Add(new Key(key, type, descending));
        _signature = null;
        return this;
    }

    /// <summary>Orders the query and, with a cursor, keeps only the rows after it.</summary>
    public IQueryable<T> Apply(IQueryable<T> query, string? cursor)
    {
        if (_keys.Count == 0) throw new InvalidOperationException("A keyset order needs at least one key.");

        if (!string.IsNullOrEmpty(cursor))
            query = query.Where(After(Decode(cursor)));

        IOrderedQueryable<T>? ordered = null;
        foreach (var key in _keys)
        {
            string method = ordered is null
                ? key.Descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy)
                : key.Descending ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy);
            var call = Expression.Call(typeof(Queryable), method, [typeof(T), key.Type], (ordered ?? query).Expression, Expression.Quote(key.Selector));
            ordered = (IOrderedQueryable<T>)query.Provider.CreateQuery<T>(call);
        }
        return ordered!;
    }

    /// <summary>
    /// Projects each row with its key values. EF Core evaluates the key array
    /// in the final projection, so the selector still reads only its columns
    /// plus the keys.
    /// </summary>
    public Expression<Func<T, KeysetRow<TResult>>> WithKeys<TResult>(Expression<Func<T, TResult>> selector)
    {
        var row = selector.Parameters[0];
        var keys = _keys.Select(k => (Expression)Expression.Convert(Replace(k.Selector, row), typeof(object)));
        var body = Expression.New(
            typeof(KeysetRow<TResult>).GetConstructors()[0],
            selector.Body,
            Expression.NewArrayInit(typeof(object), keys));
        return Expression.Lambda<Func<T, KeysetRow<TResult>>>(body, row);
    }

    /// <summary>The cursor that continues after a row with these key values.</summary>
    public string Encode(object?[] keys)
    {
        var payload = new CursorPayload { S = Signature, V = keys.Select(k => JsonSerializer.SerializeToElement(k)).ToArray() };
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private object?[] Decode(string cursor)
    {
        try
        {
            string base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var payload = JsonSerializer.Deserialize<CursorPayload>(Convert.FromBase64String(base64));

            // A cursor of another sort order would continue at a wrong place.
            if (payload is null || payload.S != Signature || payload.V.Length != _keys.Count)
                throw new InvalidPaginationException("The cursor does not belong to this list or sort order.");

            var values = new object?[_keys.Count];
            for (int i = 0; i < _keys.Count; i++)
                values[i] = payload.V[i].Deserialize(_keys[i].Type) ?? throw new InvalidPaginationException("Invalid cursor.");
            return values;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or NotSupportedException or ArgumentException)
        {
            throw new InvalidPaginationException("Invalid cursor.");
        }
    }

    /// <summary>(k1 &gt; v1) OR (k1 = v1 AND k2 &gt; v2) OR … with &lt; for descending keys.</summary>
    private Expression<Func<T, bool>> After(object?[] values)
    {
        var row = Expression.Parameter(typeof(T), "x");
        Expression? any = null;

        for (int i = 0; i < _keys.Count; i++)
        {
            Expression clause = Compare(Replace(_keys[i].Selector, row), Value(values[i], _keys[i].Type), _keys[i].Descending);
            for (int j = i - 1; j >= 0; j--)
                clause = Expression.AndAlso(Expression.Equal(Replace(_keys[j].Selector, row), Value(values[j], _keys[j].Type)), clause);
            any = any is null ? clause : Expression.OrElse(any, clause);
        }

        return Expression.Lambda<Func<T, bool>>(any!, row);
    }

    private static Expression Compare(Expression left, Expression right, bool descending)
    {
        Type type = left.Type;
        if (type.IsEnum)
        {
            type = Enum.GetUnderlyingType(type);
            left = Expression.Convert(left, type);
            right = Expression.Convert(right, type);
        }

        if (type.IsPrimitive && type != typeof(bool) && type != typeof(char) || HasComparisonOperator(type))
            return descending ? Expression.LessThan(left, right) : Expression.GreaterThan(left, right);

        // string, Guid, bool…: providers translate Compare/CompareTo into SQL comparisons.
        Expression compared = type == typeof(string)
            ? Expression.Call(typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!, left, right)
            : Expression.Call(left, type.GetMethod(nameof(IComparable.CompareTo), [type])!, right);
        var zero = Expression.Constant(0);
        return descending ? Expression.LessThan(compared, zero) : Expression.GreaterThan(compared, zero);
    }

    private static bool HasComparisonOperator(Type type) => type.GetMethod("op_GreaterThan", [type, type]) is not null;

    /// <summary>A captured value, so EF Core sends it as a parameter and reuses the query plan.</summary>
    private static Expression Value(object? value, Type type)
    {
        var holder = Activator.CreateInstance(typeof(KeysetValue<>).MakeGenericType(type), value)!;
        return Expression.Property(Expression.Constant(holder), "Value");
    }

    private static Expression Replace(LambdaExpression lambda, ParameterExpression row)
        => new ParameterSwap(lambda.Parameters[0], row).Visit(lambda.Body);

    private sealed class ParameterSwap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    private string Signature => _signature ??= Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        typeof(T).FullName + "|" + string.Join(",", _keys.Select(k => (k.Descending ? "-" : "+") + Normalize(k.Selector)))))).Substring(0, 12);

    // Parameter names differ between declarations of the same key ("o => o.Id" vs "x => x.Id").
    private static string Normalize(LambdaExpression selector)
        => Replace(selector, Expression.Parameter(typeof(T), "_")).ToString();

    private sealed class CursorPayload
    {
        public string S { get; set; } = string.Empty;
        public JsonElement[] V { get; set; } = [];
    }
}

/// <summary>Holds a cursor value as a member access so query providers parameterize it.</summary>
internal sealed class KeysetValue<TValue>(TValue value)
{
    public TValue Value { get; } = value;
}
