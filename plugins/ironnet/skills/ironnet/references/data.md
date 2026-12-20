<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Data: filtering, paging, events, sagas, encryption, history, tenants, search, workflows, comments/attachments/activity, import/export

## Filtering, sorting and specifications

```csharp
public class GetOrdersQuery : IPaginatedRequest, IRequest<PaginateResponse<OrderDto>>, IFilterableRequest
{
    public string? Filter { get; set; }    // status eq 'Paid' and (total ge 100 or customer contains 'ltd')
    public string? Sort { get; set; }      // -createdAt,code
}

private static readonly QueryFields<Order> Fields = new QueryFields<Order>()
    .Field("status", o => o.Status).Field("total", o => o.Total)
    .Field("customer", o => o.Customer.Name, sort: false).Field("createdAt", o => o.CreatedAt);
// or QueryFields<Order>.FromAttributes() with [Filterable] / [Sortable] on the entity

var page = await _orders.PaginateAsync(request.Page, request.Size,
    predicate: Fields.Filter(request.Filter), orderBy: Fields.Sort(request.Sort));
```

Only listed fields can be used; errors are 400 `InvalidFilterException`: the message from the
language key `Exceptions.Filter.Invalid`, the parser's detail with the position in `errors`.

When the request may only see some rows, pass them as the scope: the client's filter is ANDed to
it, so `... or 1 eq 1`-style input cannot widen it.

```csharp
predicate: Fields.Filter(request.Filter, x => x.UserId == currentUserId)
```

`[Cacheable("Orders-page-{Page}-size-{Size}")]` on an `IFilterableRequest` needs no `{Filter}`:
the key gets a hash of the filter and sort, and keeps the `Orders` prefix for `[CacheRemove]`.

### Cursor (keyset) paging

For long lists and infinite scroll, page by cursor instead of page number: the next page
continues after the last row with a WHERE on the sort keys, so page 1000 is as fast as page 1 and
rows added meanwhile do not shift or repeat rows. There is no total count.

```csharp
public class GetOrdersQuery : CursorPaginatedRequest, IRequest<CursorPage<OrderDto>>
{
    public string? Sort { get; set; }
}

var order = Fields.Keyset(request.Sort, o => o.Id);   // sort keys + unique tie-breaker
var page = await _orders.CursorPaginateAsync(request.Cursor, request.Size, o => new OrderDto(...), order);
// { items: [...], size: 20, nextCursor: "eyJT...", hasMore: true }
```

Without an order the repository uses CreatedAt, then Id (both descending); by hand:
`new KeysetOrder<Order>().Descending(o => o.Total).Ascending(o => o.Id)`, or
`query.ToCursorPageAsync(order, cursor, size)` on any query. Key columns must not be null.
A cursor is only accepted by the same sort order; anything else is 400
`InvalidPaginationException`. `PaginationGuardBehavior` limits `Size` as for page numbers.

```csharp
public sealed class OpenOrdersOf : Specification<Order>
{
    public OpenOrdersOf(Guid customerId)
    {
        Where(o => o.CustomerId == customerId && o.Status != OrderStatus.Closed);
        Include(q => q.Include(o => o.Lines));
        OrderByDescending(o => o.CreatedAt);
    }
}

var orders = await _orders.ListAsync(new OpenOrdersOf(id).And(new PaidOrders()));
```

## Domain events and the outbox

Side effects of a change (mails, webhooks, cache warm-up) must happen only if the change was
committed, and must not be lost if the process stops right after the commit. IronNet stores
domain events in an outbox table inside the same transaction and publishes them afterwards:

```csharp
public record OrderPlaced(Guid OrderId, decimal Total) : IDomainEvent;

order.AddDomainEvent(new OrderPlaced(order.Id, order.Total));   // in the entity or the handler

public class SendOrderMail : INotificationHandler<OrderPlaced> { ... }   // runs after the commit

// setup
modelBuilder.ApplyIronNetOutbox();                       // OnModelCreating, then add a migration
builder.Services.AddIronNetOutbox<AppDbContext>(builder.Configuration);
```

Delivery is at-least-once: make handlers idempotent. Failed events are retried with exponential
backoff and dead-lettered after `MaxAttempts` (`DeadLetteredAt`); set it back to null to retry.

### Between services (RabbitMQ, Azure Service Bus)

```csharp
[IntegrationEvent("orders.placed")]
public sealed record OrderPlaced(Guid OrderId, decimal Total) : IIntegrationEvent;
order.AddDomainEvent(new OrderPlaced(order.Id, order.Total));    // stored with the order, as before

// publishing service: integration events leave through the outbox to the broker
services.AddIronNetOutbox<AppDbContext>(configuration);
services.AddIronNetRabbitMqPublisher(configuration);              // or AddIronNetServiceBusPublisher

// consuming service: INotificationHandler<OrderPlaced> runs once per message
services.AddIronNetInbox<BillingDbContext>(events => events.Add<OrderPlaced>());   // modelBuilder.ApplyIronNetInbox()
services.AddIronNetRabbitMqConsumer<BillingDbContext>(configuration);              // or AddIronNetServiceBusConsumer
```

The outbox message id travels as the message id. The consumer writes it to `InboxMessages`
in the same transaction as the handler's changes, so redeliveries are skipped. RabbitMQ uses a
durable topic exchange, publisher confirms, one queue per service, a retry with growing delay,
and `{Queue}.dead` after `MaxAttempts`. On Service Bus a failed message is abandoned and
dead-lettered by the subscription's MaxDeliveryCount; filter subscriptions on `Subject` (the
event name). Both packages are separate from the `IronNet` meta package.

## Sagas

A process of several steps that must all happen or be undone (reserve stock → charge → wait for
the shipment → notify) is a `Saga<TData>`. Each step may have a compensation; when a step keeps
failing, the completed steps are compensated in reverse order.

```csharp
public sealed class OrderSaga(IStockService stock, IPaymentGateway payments) : Saga<OrderSagaData>
{
    protected override void Define(SagaDefinition<OrderSagaData> saga)
    {
        saga.Step("reserve-stock")
            .Do((ctx, ct) => stock.ReserveAsync(ctx.Data.OrderId, ct))
            .Compensate((ctx, ct) => stock.ReleaseAsync(ctx.Data.OrderId, ct));
        saga.Step("charge")
            .Do(async (ctx, ct) =>
            {
                var result = await payments.ChargeAsync(ctx.Data.Amount, ctx.IdempotencyKey, ct);
                if (!result.Succeeded) ctx.Abort("card declined");      // no retry: compensate now
                ctx.Data.PaymentId = result.PaymentId;                   // saved after the step
            })
            .Compensate((ctx, ct) => payments.RefundAsync(ctx.Data.PaymentId!, ct))
            .Retry(3, TimeSpan.FromSeconds(30));
        saga.WaitFor("shipped", TimeSpan.FromDays(2), (ctx, payload, ct) =>
        {
            ctx.Data.TrackingNo = payload.GetProperty("trackingNo").GetString();
            return Task.CompletedTask;
        });
        saga.Step("notify").Do((ctx, ct) => mail.SendShippedAsync(ctx.Data, ct));
    }
}

// setup
modelBuilder.ApplyIronNetSagas();                                   // then add a migration
services.AddIronNetSagas<AppDbContext>(configuration, typeof(OrderSaga).Assembly);

// in a command handler: starts only if the command commits
await sagas.StartAsync<OrderSaga>(new OrderSagaData { OrderId = order.Id, Amount = order.Total },
    correlationKey: order.Id.ToString());

// in the carrier's webhook command
await sagas.SignalAsync<OrderSaga>(orderId.ToString(), "shipped", new { trackingNo });
```

A background service runs the sagas (several instances share the work; each saga runs in one at a
time). Progress and `Data` are saved after every step, so a step runs **at least once**: make it
idempotent and pass `ctx.IdempotencyKey` (the same for every attempt) to services that take one.
A step is retried `Retry(n, delay)` times (default `MaxAttempts` with exponential backoff), then the
saga compensates; `ctx.Abort(reason)` compensates at once. A `WaitFor` step that gets no signal in
time compensates too. A compensation that keeps failing (`MaxCompensationAttempts`) leaves the saga
`Failed` with `LastError` for a person to handle. `ISagaRunner.GetAsync(id)` reports status, step,
attempts and data. `correlationKey` refuses a second saga of the same type for the same key.

Tables: `Sagas`, `SagaSignals`. Options: "IronNet:Services:Sagas" (`BatchSize`,
`PollingIntervalSeconds`, `MaxAttempts`, `MaxCompensationAttempts`, `LockSeconds`, `RetentionDays`).

## Field encryption

```csharp
public class Customer
{
    [Encrypted] public string IdentityNumber { get; set; } = "";
    [BlindIndex(nameof(IdentityNumber))] public string? IdentityNumberIndex { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options, IEncryptionService encryption) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder b) => b.ApplyIronNetEncryption(encryption);
}

services.AddDbContext<AppDbContext>((sp, o) => o.UseSqlServer(cs).UseIronNetEncryption(sp));

var customer = await db.Customers.SingleOrDefaultAsync(c => c.IdentityNumberIndex == indexer.Compute(input));
```

The database holds only ciphertext; code sees plain text. Set `IronNet:Services:Encryption:BlindIndexKey` once and never
change it; `Key` can rotate (`PreviousKeys`).

## Change history

```csharp
services.AddDbContext<AppDbContext>((sp, o) => o.UseSqlServer(cs).UseIronNet().UseIronNetChangeHistory(sp));
modelBuilder.ApplyIronNetChangeHistory();   // EntityChanges table

[TrackChanges] public class Product : Entity<Guid> { [SensitiveData] public string? Secret { get; set; } ... }

var history = await context.HistoryOf<Product>(id).ToListAsync();
```

## Multi-tenancy

```csharp
builder.Services.AddIronNetMultiTenancy(builder.Configuration);
app.UseAuthentication();
app.UseIronNetMultiTenancy();

public class Invoice : Entity<Guid>, ITenantEntity { public string TenantId { get; set; } = ""; ... }

public class AppDbContext(DbContextOptions<AppDbContext> o, ITenantContext tenant) : DbContext(o), ITenantDbContext
{
    public string? CurrentTenantId => tenant.TenantId;
    protected override void OnModelCreating(ModelBuilder b)
        => b.ApplyConfigurationsFromAssembly(GetType().Assembly).ApplyIronNetMultiTenancy(this).ApplyIronNetConventions();
}
```

Every query on a tenant entity is limited to the current tenant (none without a tenant); new rows get
the tenant id; cache keys are separated per tenant. Put the tenant in the token as the `tenant_id`
claim: a header or subdomain naming another tenant is then refused. Jobs switch tenants with
`using (tenantContext.Use(id)) { ... }`; host reports use `query.AcrossTenants()`.

## Full-text search

```csharp
[SearchIndex("products")]
public class Product : Entity<Guid>
{
    [Searchable(3)] public string Name { get; set; }
    [Searchable] public string Description { get; set; }
    [SearchFilter] public string Category { get; set; }
    [SearchStored] public decimal Price { get; set; }   // returned, not searched
}

builder.Services.AddIronNetSearch(builder.Configuration).Sync<Product>();
builder.Services.AddDbContext<AppDbContext>((sp, o) => o.UseSqlServer(cs).UseIronNetSearch(sp));

var result = await _products.SearchAsync(new SearchQuery("darbeli matk", Page: 0, Size: 20,
    Filters: new Dictionary<string, string> { ["Category"] = "tools" }));   // ISearchIndex<Product>
```

Every word must match, the last one as a prefix (search as you type); matches in heavier fields rank first.
Turkish letters and accents are folded ("ISIKLI" finds "Işıklı"). Hits hold the key and the indexed
properties only, nothing else of the entity leaks into the index. `Sync<T>()` indexes saved entities and
removes deleted and soft-deleted ones after SaveChanges; a search server that is down does not fail the save
(the error is logged, `ReindexAsync` repairs the index). `Index<T>()` registers an index without sync.

```json
"IronNet": { "Services": { "Search": {
  "Provider": "Meilisearch", "Url": "http://localhost:7700", "ApiKey": "", "IndexPrefix": "prod_"
} } }
```

`Memory` (default) keeps the index in the process: tests, development and small data sets.

## Workflows and approvals

A state machine per entity, with who may make each move:

```csharp
public sealed class ExpenseWorkflow : Workflow<Expense, ExpenseState, ExpenseAction>
{
    public ExpenseWorkflow()
    {
        Permit(ExpenseState.Draft, ExpenseAction.Submit, ExpenseState.Pending)
            .When((e, user) => e.OwnerId == user.UserId, "Exceptions.Expense.NotOwner");
        Permit(ExpenseState.Pending, ExpenseAction.Approve, ExpenseState.Approved)
            .RequirePermission("Expenses.Approve")
            .When((e, user) => e.OwnerId != user.UserId, "Exceptions.Expense.OwnApproval");
        Permit(ExpenseState.Pending, ExpenseAction.Reject, ExpenseState.Rejected)
            .RequirePermission("Expenses.Approve").RequireComment();
        Permit([ExpenseState.Draft, ExpenseState.Pending], ExpenseAction.Cancel, ExpenseState.Cancelled);
    }
}

builder.Services.AddIronNetWorkflows<AppDbContext>(typeof(ExpenseWorkflow).Assembly);
// OnModelCreating: modelBuilder.ApplyIronNetWorkflows();

// in a command handler
_workflows.Fire(_expenseWorkflow, expense, ExpenseAction.Approve, request.Comment);
// no SaveChanges: the command's transaction saves the state and its history row together
```

The entity implements `IHasState<TState>`; its state changes only through `Fire`, so a request cannot jump
from Draft to Approved by sending the field. `Fire` answers 409 when the trigger is not possible in the current
state (someone moved it meanwhile), 403 without the permission or role, 400 when a rule fails or a required
comment is missing. Each move adds a `WorkflowTransition` row (who, impersonator, from, to, comment, time;
`HistoryAsync`) and raises `WorkflowStateChanged` on entities with domain events, in the same SaveChanges.
`Available(...)` lists the triggers the current user may fire, for the buttons of the UI.
Language keys: `Exceptions.Workflow.InvalidTransition`, `Exceptions.Workflow.NotPermitted`,
`Exceptions.Workflow.CommentRequired`.

## Comments, attachments and activity

Comments, files and a history line on any entity, without a table per type. `EntityRef.Of<Order>(id)` names the
record; three tables hold everything: `EntityComments`, `EntityAttachments` and `ActivityEntries`.

```csharp
// OnModelCreating (before ApplyIronNetMultiTenancy / ApplyIronNetConventions, which add the tenant and soft-delete filters)
modelBuilder.ApplyIronNetCollaboration().ApplyIronNetConventions();

// Program.cs (attachments need an IStorageService: AddIronNetStorage)
builder.Services.AddIronNetCollaboration<AppDbContext>(builder.Configuration);
```

```csharp
[RequirePermission("Orders.Comment")]
public sealed class AddOrderCommentCommand : ICommand<Guid>
{
    public Guid OrderId { get; set; }
    public string Body { get; set; } = "";
    public Guid? ReplyTo { get; set; }
    public List<string> Mentions { get; set; } = [];
}

public sealed class AddOrderCommentHandler(IComments comments, OrderBusinessRules rules)
    : IRequestHandler<AddOrderCommentCommand, Guid>
{
    public async Task<Guid> Handle(AddOrderCommentCommand request, CancellationToken cancellationToken)
    {
        await rules.MustBeVisibleAsync(request.OrderId, cancellationToken);   // the services do not check the record itself
        var comment = await comments.AddAsync(EntityRef.Of<Order>(request.OrderId), request.Body,
            parentId: request.ReplyTo, mentions: request.Mentions, cancellationToken: cancellationToken);
        return comment.Id;   // the command's transaction saves the comment, its activity line and its outbox message
    }
}
```

- **`IComments`**: `AddAsync` (the current user is the author; a reply to a reply joins the top-level thread),
  `EditAsync` and `DeleteAsync` (only the author or users with `ModeratePermission`, otherwise 403; deleting removes the
  replies too, as soft delete), `ListAsync` (threads, oldest first) and `CountAsync`.
- **`IAttachments`**: `AddAsync(target, stream, fileName, contentType)` stores the file through `IStorageService` at once
  (its upload checks apply) and adds the row; `ListAsync`, `OpenAsync` (row and stream; 404 when either is gone),
  `UrlAsync` (signed link on S3/Azure, null on local storage), `DeleteAsync` (soft delete, the file stays) and
  `PurgeDeletedAsync(olderThan)`, which removes files and rows from a job and saves by itself.
- **`IActivityFeed`**: `Record(target, verb, data)` adds a line by the current user (null actor for jobs) with
  `data` as JSON; `ForAsync(target, take, before)` and `ByActorAsync(userId, take, before)` page newest first by time.
  Comments and attachments record `commented`, `comment.edited`, `comment.deleted`, `attached` and
  `attachment.deleted` (`ActivityVerbs`); record your own ("status.changed") next to your changes.
- **Events**: `CommentAdded` (with the mentioned user ids, the author left out) and `AttachmentAdded` are domain events,
  so they go through the outbox and their handlers run only after the save. Notify mentioned users there:

```csharp
public sealed class NotifyMentioned(INotificationService notifications) : INotificationHandler<CommentAdded>
{
    public Task Handle(CommentAdded e, CancellationToken cancellationToken) => e.Mentioned.Count == 0
        ? Task.CompletedTask
        : notifications.SendAsync(new NotificationMessage
        {
            Type = "comment.mention", Title = "Notifications.Mentioned", Link = $"/orders/{e.EntityId}"
        }, e.Mentioned, cancellationToken);
}
```

Nothing is saved by the services (except the purge): they add to your DbContext, and the command's transaction
commits the comment, its activity line and its outbox message together. Call them from commands, never from queries. The rows are tenant entities (`ITenantEntity`), so with
multi-tenancy each tenant sees only its own. The services do not check that the user may see the record itself:
check that in your handler (load the order with its own permission) before you comment on it or list its comments.

Options (`IronNet:Services:Collaboration`): `MaxCommentLength` (10000), `ModeratePermission` (`Comments.Moderate`),
`StorageFolder` (`attachments`), `RecordActivity` (true). Language keys: `Exceptions.Collaboration.SignIn`,
`.NotOwner`, `.NotFound`, `.EmptyComment`, `.CommentTooLong`, `.WrongThread`, `.FileName`.

## Import and export (CSV, Excel)

```csharp
builder.Services.AddIronNetDataExchange(builder.Configuration);

public class ProductRow
{
    [ExchangeColumn(Header = "Products.Name", Order = 1, Required = true)] public string Name { get; set; } = "";
    [ExchangeColumn(Format = "yyyy-MM-dd")] public DateTime CreatedAt { get; set; }
    [ExchangeIgnore] public string InternalNote { get; set; } = "";
}

// export (an empty list gives a template to fill in)
var file = await _exporter.ExportFileAsync(rows, DataFormat.Xlsx, "products");
return File(file.Content, file.ContentType, file.FileName);

// import
DataFormats.TryFromFileName(upload.FileName, out var format);
var result = await _importer.ImportAsync<ProductRow>(upload.OpenReadStream(), format);
if (!result.IsValid) return BadRequest(result.Errors);   // row number, column, message
```

Headers are language keys: exported translated, accepted on import as translation, key or property
name. Text starting with `=`, `+`, `-`, `@` is written to CSV with a leading `'` (formula injection);
Excel files hold text cells, never formulas. Rows, errors, cell length and file size are limited
(`IronNet:Services:DataExchange`), the size also for the inflated xlsx contents.

## Personal data (KVKK / GDPR)

```csharp
[DataSubject(nameof(Id))]                      // whose data a row is; or [DataSubject] on a property
public class Customer : Entity<Guid>
{
    [PersonalData(ErasureMode.Unique)] public string Email { get; set; }   // "erased-…", stays unique
    [PersonalData] public string FullName { get; set; }                    // "[erased]"
    [PersonalData] public string? Phone { get; set; }                      // null
}

public class Invoice : Entity<int>
{
    [DataSubject] public Guid CustomerId { get; set; }
    [PersonalData(ErasureMode.Keep)] public string BillingAddress { get; set; }   // exported, kept (tax law)
}

[EraseByDeleting] public class SupportMessage : Entity<int> { [DataSubject] public string AuthorId { get; set; } ... }

services.AddIronNetPersonalData<AppDbContext>();
var export = await _personalData.ExportAsync(userId);   // right of access: export.ToJson()
var report = await _personalData.EraseAsync(userId);    // right to erasure, one SaveChanges
```

Rows are found through every `[DataSubject]` property, including soft-deleted rows and rows of
every tenant. `[PersonalData]` values are masked in the change history, and erasure also masks
them in history written before the attribute was added.
