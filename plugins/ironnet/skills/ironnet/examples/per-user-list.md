# A list limited to the caller: "my orders"

Two lists of the same entity: the caller's own (any signed-in user) and everyone's (administrators).
Three things make the first one safe, and each is a real leak when missing:

1. the user id comes from `ICurrentUserService`, never from the request;
2. it is passed as the **scope** of the filter, so the client's `?filter=` cannot widen it;
3. the cache key is per user (`PerUser = true`).

`/ironnet:check` reports a cached list whose handler reads the current user without `PerUser`, and a
handler that reads the current user but filters without a scope.

## The caller's list

```csharp
// Queries/GetMine/GetMyOrdersQuery.cs
[SkipRateLimit]
[Cacheable("Orders-mine-page-{Page}-size-{Size}", 30, PerUser = true)]
public class GetMyOrdersQuery : IPaginatedRequest, IRequest<PaginateResponse<GetMyOrdersQueryItemDto>>, IFilterableRequest
{
    public string? Filter { get; set; }
    public string? Sort { get; set; }
}
```

No `[RequirePermission]`: every signed-in user may see their own orders. It is still not anonymous
(no `[AllowAnonymousRequest]`), so the pipeline refuses callers without a token.

```csharp
// Queries/GetMine/GetMyOrdersHandler.cs
public class GetMyOrdersHandler(IOrderRepository orders, ICurrentUserService currentUser, IMapper mapper)
    : IRequestHandler<GetMyOrdersQuery, PaginateResponse<GetMyOrdersQueryItemDto>>
{
    public async Task<PaginateResponse<GetMyOrdersQueryItemDto>> Handle(GetMyOrdersQuery request, CancellationToken cancellationToken)
    {
        // The pipeline already refused anonymous callers; the id is a string in the token.
        Guid userId = Guid.Parse(currentUser.UserId!);

        Paginate<Order, Guid> page = await orders.PaginateAsync(
            page: request.Page,
            size: request.Size,
            // The scope is ANDed with the client's whole filter: "status eq 'Paid' or userId ne …"
            // still returns only this user's rows.
            predicate: OrderQueryFields.Fields.Filter(request.Filter, x => x.UserId == userId),
            orderBy: OrderQueryFields.Fields.Sort(request.Sort) ?? (x => x.OrderByDescending(x => x.CreatedAt)),
            cancellationToken: cancellationToken);
        return mapper.Map<PaginateResponse<GetMyOrdersQueryItemDto>>(page);
    }
}
```

## Everyone's list, for administrators

```csharp
[SkipRateLimit]
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("Orders.List")]
[Cacheable("Orders-page-{Page}-size-{Size}", 30)]      // the same for every administrator: not per user
public class GetPaginateOrderQuery : IPaginatedRequest, IRequest<PaginateResponse<GetPaginateOrderQueryItemDto>>, IFilterableRequest
{
    public string? Filter { get; set; }
    public string? Sort { get; set; }
}
// handler: OrderQueryFields.Fields.Filter(request.Filter) with no scope
```

## One list for both, by role

When the same endpoint serves both, the scope depends on the caller and the cache must be per user:

```csharp
[Cacheable("Orders-page-{Page}-size-{Size}", 30, PerUser = true)]
...
// The scope parameter is not nullable: call the overload without it only for those who see everything.
Expression<Func<Order, bool>>? predicate = currentUser.HasPermission("Orders.ViewAll")
    ? OrderQueryFields.Fields.Filter(request.Filter)
    : OrderQueryFields.Fields.Filter(request.Filter, x => x.UserId == userId);
```

A `{UserId}` route value in the key is **not** a replacement for `PerUser`: if the handler replaces
it with the caller's id for non-administrators, the page is cached under the requested id and the
next caller with that route gets it.

## Commands keep the lists fresh

Every command that changes orders removes both lists, since they share the prefix:

```csharp
[CacheRemove("Orders", true)]       // "Orders-page-…" and "Orders-mine-page-…", for every user
```

## Single rows

`GetById` for the caller's own row checks the owner in the rule, not only in the list:

```csharp
public async Task<Order> MustBeOwnByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    => await orders.GetSingleAsync(predicate: x => x.Id == id && x.UserId == userId, cancellationToken: cancellationToken)
       ?? throw new OrderNotFoundException(localization.Translate("Exceptions.Order.NotFound"));
```

Answer "not found" for another user's id, not "forbidden": a 403 tells the caller the id exists.

## QueryFields

List what users may filter by; never `userId` of other users as a way in (the scope blocks it, but
keeping it out makes the intent clear), and never secrets, hashes or codes:

```csharp
public static readonly QueryFields<Order> Fields = new QueryFields<Order>()
    .Field("number", x => x.Number)
    .Field("status", x => x.Status)
    .Field("total", x => x.Total)
    .Field("createdAt", x => x.CreatedAt);
```
