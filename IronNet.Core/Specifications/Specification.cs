using System.Linq.Expressions;
using IronNet.Core.Querying;

namespace IronNet.Core.Specifications;

/// <summary>
/// A named, reusable query rule ("active orders of a customer"). Instead of
/// repeating the same Where/Include/OrderBy in several handlers, describe it
/// once and pass it to the repository:
/// <code>
/// public sealed class OpenOrdersOf : Specification&lt;Order&gt;
/// {
///     public OpenOrdersOf(Guid customerId)
///     {
///         Where(o => o.CustomerId == customerId &amp;&amp; o.Status != OrderStatus.Closed);
///         Include(q => q.Include(o => o.Lines).ThenInclude(l => l.Product));
///         OrderByDescending(o => o.CreatedAt);
///     }
/// }
/// var orders = await _orders.ListAsync(new OpenOrdersOf(customerId), ct);
/// </code>
/// Specifications combine with <c>And</c>, <c>Or</c> and <c>Not</c>, and
/// <see cref="IsSatisfiedBy"/> applies the same rule to an object in memory.
/// </summary>
public class Specification<T>
{
    private readonly List<Func<IQueryable<T>, IQueryable<T>>> _includes = [];
    private Func<T, bool>? _compiled;

    /// <summary>The filter; null matches everything.</summary>
    public Expression<Func<T, bool>>? Criteria { get; private set; }

    /// <summary>Include chains (Include/ThenInclude) applied before the query runs.</summary>
    public IReadOnlyList<Func<IQueryable<T>, IQueryable<T>>> Includes => _includes;

    /// <summary>The order of the results; null keeps the repository's default.</summary>
    public Func<IQueryable<T>, IOrderedQueryable<T>>? Order { get; private set; }

    /// <summary>Include soft-deleted rows.</summary>
    public bool IncludeDeleted { get; protected set; }

    /// <summary>Track the loaded entities (only when the handler changes them).</summary>
    public bool AsTracking { get; protected set; }

    /// <summary>Adds a condition; several calls are combined with AND.</summary>
    protected void Where(Expression<Func<T, bool>> criteria)
    {
        Criteria = Criteria is null ? criteria : Combine(Criteria, criteria, Expression.AndAlso);
        _compiled = null;
    }

    protected void Include(Func<IQueryable<T>, IQueryable<T>> include) => _includes.Add(include);

    protected void OrderBy<TKey>(Expression<Func<T, TKey>> key) => Order = q => q.OrderBy(key);

    protected void OrderByDescending<TKey>(Expression<Func<T, TKey>> key) => Order = q => q.OrderByDescending(key);

    /// <summary>Uses a client sort string ("-createdAt,name") through allowed fields.</summary>
    protected void OrderBy(QueryFields<T> fields, string? sort)
    {
        if (fields.Sort(sort) is { } order) Order = order;
    }

    /// <summary>Applies the same criteria to an object in memory (e.g. in a business rule).</summary>
    public bool IsSatisfiedBy(T candidate)
        => Criteria is null || (_compiled ??= Criteria.Compile())(candidate);

    /// <summary>A specification from a plain condition.</summary>
    public static Specification<T> Create(Expression<Func<T, bool>> criteria)
    {
        var specification = new Specification<T>();
        specification.Where(criteria);
        return specification;
    }

    /// <summary>Both rules; includes and order come from the left operand.</summary>
    public Specification<T> And(Specification<T> other) => With(other, Expression.AndAlso);

    /// <summary>Either rule; includes and order come from the left operand.</summary>
    public Specification<T> Or(Specification<T> other) => With(other, Expression.OrElse);

    public Specification<T> Not()
    {
        var result = CopyShape();
        if (Criteria is not null)
            result.Criteria = Expression.Lambda<Func<T, bool>>(Expression.Not(Criteria.Body), Criteria.Parameters);
        return result;
    }

    private Specification<T> With(Specification<T> other, Func<Expression, Expression, BinaryExpression> join)
    {
        var result = CopyShape();
        result.Criteria = (Criteria, other.Criteria) switch
        {
            (null, var right) => right,
            (var left, null) => left,
            var (left, right) => Combine(left!, right!, join)
        };
        return result;
    }

    private Specification<T> CopyShape()
    {
        var copy = new Specification<T> { Order = Order, IncludeDeleted = IncludeDeleted, AsTracking = AsTracking };
        copy._includes.AddRange(_includes);
        return copy;
    }

    private static Expression<Func<T, bool>> Combine(Expression<Func<T, bool>> left, Expression<Func<T, bool>> right, Func<Expression, Expression, BinaryExpression> join)
    {
        var parameter = left.Parameters[0];
        var rightBody = new ParameterReplacer(right.Parameters[0], parameter).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(join(left.Body, rightBody), parameter);
    }
}
