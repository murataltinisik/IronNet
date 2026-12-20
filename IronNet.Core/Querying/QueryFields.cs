using System.Linq.Expressions;
using System.Reflection;
using IronNet.Core.Attributes;

namespace IronNet.Core.Querying;

/// <summary>
/// The fields of <typeparamref name="T"/> that clients may filter and sort
/// on, with the names they use. Nothing outside this list is reachable.
/// Build it once (static field) and reuse it:
/// <code>
/// private static readonly QueryFields&lt;Order&gt; Fields = new QueryFields&lt;Order&gt;()
///     .Field("status", x => x.Status)
///     .Field("total", x => x.Total)
///     .Field("customer", x => x.Customer.Name)        // nested
///     .Field("createdAt", x => x.CreatedAt, filter: false);  // sort only
/// </code>
/// </summary>
public sealed class QueryFields<T>
{
    internal sealed record FieldInfo(string Name, LambdaExpression Selector, Type Type, bool CanFilter, bool CanSort);

    private readonly Dictionary<string, FieldInfo> _fields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Limits that keep a client from sending very expensive queries.</summary>
    public int MaxFilterLength { get; init; } = 2000;
    public int MaxConditions { get; init; } = 30;
    public int MaxSortFields { get; init; } = 5;

    public QueryFields<T> Field<TValue>(string name, Expression<Func<T, TValue>> selector, bool filter = true, bool sort = true)
    {
        _fields[name] = new FieldInfo(name, selector, typeof(TValue), filter, sort);
        return this;
    }

    /// <summary>Fields from [Filterable] / [Sortable] properties of <typeparamref name="T"/>.</summary>
    public static QueryFields<T> FromAttributes()
    {
        var fields = new QueryFields<T>();
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var filterable = property.GetCustomAttribute<FilterableAttribute>();
            var sortable = property.GetCustomAttribute<SortableAttribute>();
            if (filterable is null && sortable is null) continue;

            string name = filterable?.Name ?? sortable?.Name ?? char.ToLowerInvariant(property.Name[0]) + property.Name[1..];
            var parameter = Expression.Parameter(typeof(T), "x");
            var selector = Expression.Lambda(Expression.Property(parameter, property), parameter);
            fields._fields[name] = new FieldInfo(name, selector, property.PropertyType, filterable is not null, sortable is not null);
        }
        return fields;
    }

    private List<(FieldInfo Field, bool Descending)> SortKeys(string? sort)
    {
        var keys = new List<(FieldInfo Field, bool Descending)>();
        if (string.IsNullOrWhiteSpace(sort)) return keys;

        foreach (string raw in sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool descending = raw.StartsWith('-');
            string name = raw.TrimStart('-', '+');
            var field = Find(name);
            if (field is not { CanSort: true })
                throw new Exceptions.InvalidFilterException($"Sorting by '{name}' is not allowed.");
            keys.Add((field, descending));
        }

        if (keys.Count > MaxSortFields)
            throw new Exceptions.InvalidFilterException($"At most {MaxSortFields} sort fields are allowed.");
        return keys;
    }

    internal FieldInfo? Find(string name) => _fields.GetValueOrDefault(name);

    /// <summary>
    /// The predicate for <paramref name="filter"/>, or null when it is empty.
    /// Throws InvalidFilterException (400) for syntax errors, unknown fields
    /// and values of the wrong type.
    /// </summary>
    public Expression<Func<T, bool>>? Filter(string? filter)
        => string.IsNullOrWhiteSpace(filter) ? null : FilterParser<T>.Parse(filter, this);

    /// <summary>
    /// <paramref name="scope"/> AND the client's <paramref name="filter"/>: the
    /// rows a request may see ("x.UserId == me") stay enforced whatever the
    /// client sends, which a filter replacing the scope would not guarantee.
    /// </summary>
    public Expression<Func<T, bool>> Filter(string? filter, Expression<Func<T, bool>> scope)
    {
        if (Filter(filter) is not { } client) return scope;
        var body = new Rebind(client.Parameters[0], scope.Parameters[0]).Visit(client.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(scope.Body, body), scope.Parameters);
    }

    // Both lambdas must share one parameter, or EF cannot translate the combined body.
    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    /// <summary>
    /// The keyset order for a sort string ("-createdAt,code") followed by the
    /// unique <paramref name="uniqueKey"/> as tie-breaker. An empty sort orders
    /// by the unique key alone.
    /// </summary>
    public Pagination.KeysetOrder<T> Keyset<TKey>(string? sort, Expression<Func<T, TKey>> uniqueKey, bool uniqueDescending = false)
    {
        var order = new Pagination.KeysetOrder<T>();
        foreach (var (field, descending) in SortKeys(sort))
        {
            try { order.Add(field.Selector, field.Type, descending); }
            catch (ArgumentException)
            {
                throw new Exceptions.InvalidFilterException($"'{field.Name}' cannot be used to sort a cursor-paged list.");
            }
        }
        order.Add(uniqueKey, typeof(TKey), uniqueDescending);
        return order;
    }

    /// <summary>
    /// The ordering for <paramref name="sort"/> ("name,-createdAt"), or null
    /// when it is empty, ready for the repository's orderBy parameter.
    /// </summary>
    public Func<IQueryable<T>, IOrderedQueryable<T>>? Sort(string? sort)
    {
        if (string.IsNullOrWhiteSpace(sort)) return null;

        var keys = SortKeys(sort);

        return query =>
        {
            IOrderedQueryable<T>? ordered = null;
            foreach (var (field, descending) in keys)
            {
                string method = ordered is null
                    ? descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy)
                    : descending ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy);

                var call = Expression.Call(typeof(Queryable), method, [typeof(T), field.Type],
                    (ordered ?? query).Expression, Expression.Quote(field.Selector));
                ordered = (IOrderedQueryable<T>)query.Provider.CreateQuery<T>(call);
            }
            return ordered!;
        };
    }
}
