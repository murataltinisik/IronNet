<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Data

## Registration

- `ModelBuilder ApplyIronNetBilling(this ModelBuilder modelBuilder)`: Maps "Subscriptions" and "QuotaUsages". Call in OnModelCreating, then add a migration.
- `IServiceCollection AddIronNetBilling<TContext>(this IServiceCollection services, IConfiguration? configuration)`: Plans, subscriptions and quotas (options "IronNet:Services:Billing"): `ISubscriptions`, `IQuotas`, the pipeline's [RequiresPlanFeature] / [ConsumesQuota] and a background service that ends trials, past-due and cancelled subscriptions. Requires `ApplyIronNetBilling()` in the model. Register live counters with `services.AddScoped<IUsageCounter, UserCounter>()`.
- `ModelBuilder ApplyIronNetCollaboration(this ModelBuilder modelBuilder)`: Maps "EntityComments", "EntityAttachments" and "ActivityEntries". Call in OnModelCreating before ApplyIronNetMultiTenancy / ApplyIronNetConventions (they add the tenant and soft-delete filters), then add a migration.
- `IServiceCollection AddIronNetCollaboration<TContext>(this IServiceCollection services, IConfiguration? configuration = null)`: Comments, attachments and the activity feed on any entity (options "IronNet:Services:Collaboration"): `IComments`, `IAttachments` (needs an IStorageService) and `IActivityFeed`. They add to your DbContext; your SaveChanges (or unit of work) commits them. Requires `ApplyIronNetCollaboration()` in the model.
- `ModelBuilder ApplyIronNetConventions(this ModelBuilder modelBuilder)`: Applies IronNet conventions to every entity in the model. Call it at the end of OnModelCreating (after ApplyConfigurationsFromAssembly): ISoftDelete: global query filter `!IsDeleted`, for entities that do not already define a filter of their own. IConcurrencyAware: ConcurrencyStamp becomes a concurrency token.
- `DbContextOptionsBuilder UseIronNet(this DbContextOptionsBuilder builder)`: Adds the IronNet SaveChanges interceptor (timestamps, soft delete dates, concurrency stamps). Usage: `services.AddDbContext<AppDbContext>(o => o.UseSqlServer(cs).UseIronNet());`
- `DbContextOptionsBuilder<TContext> UseIronNet<TContext>(this DbContextOptionsBuilder<TContext> builder)`: Generic form, so the call can be chained where a DbContextOptionsBuilder<TContext> is expected.
- `ModelBuilder ApplyIronNetEncryption(this ModelBuilder modelBuilder, IEncryptionService encryption)`: Stores every [Encrypted] string property encrypted. Call at the end of OnModelCreating with the IEncryptionService the context received in its constructor. Encrypted columns get no length limit: ciphertext is longer than the text, so keep length rules in validation instead.
- `DbContextOptionsBuilder UseIronNetEncryption(this DbContextOptionsBuilder builder, IServiceProvider services)`: Fills [BlindIndex] properties on save. Needs IBlindIndexer (AddIronNetSecurity).
- `DbContextOptionsBuilder<TContext> UseIronNetEncryption<TContext>(this DbContextOptionsBuilder<TContext> builder, IServiceProvider services)`
- `DbContextOptionsBuilder UseIronNetChangeHistory(this DbContextOptionsBuilder builder, IServiceProvider? services = null)`: Records changes of [TrackChanges] entities. Pass the scope's service provider (AddDbContext((sp, o) => ...)) so the current user is known.
- `DbContextOptionsBuilder<TContext> UseIronNetChangeHistory<TContext>(this DbContextOptionsBuilder<TContext> builder, IServiceProvider? services = null)`: Generic form, so the call can be chained where a DbContextOptionsBuilder<TContext> is expected.
- `ModelBuilder ApplyIronNetChangeHistory(this ModelBuilder modelBuilder)`: Maps the EntityChanges table; add a migration afterwards.
- `ModelBuilder ApplyIronNetInbox(this ModelBuilder modelBuilder)`: Maps "InboxMessages". Add a migration afterwards.
- `IServiceCollection AddIronNetInbox<TContext>(this IServiceCollection services, Action<IntegrationEventRegistry> events)`: The inbox and the integration events a service consumes.
- `ModelBuilder ApplyIronNetMultiTenancy<TContext>(this ModelBuilder modelBuilder, TContext context)`: Adds the tenant filter to every ITenantEntity: queries only see the current tenant's rows, and nothing when there is no current tenant. TenantId becomes required and indexed. Call before ApplyIronNetConventions (which then adds soft delete as a second, named filter).
- `ModelBuilder ApplyIronNetOutbox(this ModelBuilder modelBuilder)`: Maps the "OutboxMessages" table. Call in OnModelCreating, then add a migration. Without it, saving an entity that raised domain events throws.
- `IServiceCollection AddIronNetOutbox<TContext>(this IServiceCollection services, IConfiguration? configuration = null)`: Registers the outbox processor and the background service that publishes events. Requires MediatR, `UseIronNet()` on the DbContext options and `ApplyIronNetOutbox()` in the model. Options: "IronNet:Services:Outbox".
- `IServiceCollection AddIronNetPersonalData<TContext>(this IServiceCollection services)`: Registers `IPersonalDataService` over `TContext`.
- `ModelBuilder ApplyIronNetSagas(this ModelBuilder modelBuilder)`: Maps the "Sagas" and "SagaSignals" tables. Call in OnModelCreating, then add a migration.
- `IServiceCollection AddIronNetSagas<TContext>(this IServiceCollection services, IConfiguration? configuration, params Assembly[] assemblies)`: Registers `ISagaRunner`, every `Saga<T>` in `assemblies` and the background service that runs them. Requires `ApplyIronNetSagas()` in the model. Options: "IronNet:Services:Sagas".
- `ModelBuilder ApplyIronNetRuntimeSettings(this ModelBuilder modelBuilder)`
- `IServiceCollection AddIronNetRuntimeSettings<TContext>(this IServiceCollection services, IConfigurationBuilder configuration)`: Database overrides on top of the configuration. Pass builder.Configuration and call this after the other configuration sources, so overrides win: `builder.Services.AddIronNetRuntimeSettings<AppDbContext>(builder.Configuration);`
- `ModelBuilder ApplyIronNetWorkflows(this ModelBuilder modelBuilder)`
- `IServiceCollection AddIronNetWorkflows<TContext>(this IServiceCollection services, params System.Reflection.Assembly[] assemblies)`: The workflow service and every `Workflow` of the assemblies, as singletons.

## `ISubscriptionObserver`

Told when the background service changes a subscription (send "your trial ended" mails here).

- `Task ChangedAsync(string ownerId, SubscriptionStatus from, SubscriptionStatus to, CancellationToken cancellationToken)`

## `IComments`

- `Task<EntityComment> AddAsync(EntityRef target, string body, Guid? parentId = null, IEnumerable<string>? mentions = null, CancellationToken cancellationToken = default)`: Adds a comment by the current user (a reply when `parentId` is given; replies to a reply join its thread). Raises `CommentAdded`. Saved with your SaveChanges.
- `Task<EntityComment> EditAsync(Guid id, string body, CancellationToken cancellationToken = default)`: Only the author or a moderator; otherwise 403.
- `Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)`: Soft-deletes the comment and its replies. Only the author or a moderator.
- `Task<IReadOnlyList<CommentThread>> ListAsync(EntityRef target, CancellationToken cancellationToken = default)`: Top-level comments, oldest first, each with its replies.
- `Task<int> CountAsync(EntityRef target, CancellationToken cancellationToken = default)`

## `IAttachments`

- `Task<EntityAttachment> AddAsync(EntityRef target, Stream content, string fileName, string? contentType = null, CancellationToken cancellationToken = default)`: Stores the file at once (the storage's upload checks apply) and adds the row, which your SaveChanges commits. Raises `AttachmentAdded`.
- `Task<IReadOnlyList<EntityAttachment>> ListAsync(EntityRef target, CancellationToken cancellationToken = default)`
- `Task<AttachmentContent> OpenAsync(Guid id, CancellationToken cancellationToken = default)`: The file's stream; 404 when the row or the file is gone. Dispose the stream.
- `Task<string?> UrlAsync(Guid id, TimeSpan expiresIn, CancellationToken cancellationToken = default)`: A signed download link when the storage supports it (S3, Azure), otherwise null: stream with OpenAsync.
- `Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)`: Soft-deletes the row; the file stays until `PurgeDeletedAsync`. Only the uploader or a moderator.
- `Task<int> PurgeDeletedAsync(TimeSpan olderThan, CancellationToken cancellationToken = default)`: Removes the files and rows of attachments deleted more than `olderThan` ago, and saves. Run it from a job; returns how many were removed.

## `IActivityFeed`

- `ActivityEntry Record(EntityRef target, string verb, object? data = null)`: Adds an entry by the current user (or the system); `data` is stored as JSON.
- `Task<IReadOnlyList<ActivityEntry>> ForAsync(EntityRef target, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default)`: Newest first; page with `before` (the last entry's At).
- `Task<IReadOnlyList<ActivityEntry>> ByActorAsync(string actorId, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default)`

## `ITenantDbContext`

Implemented by the application's DbContext so query filters and the save interceptor know the current tenant: public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant) : DbContext(options), ITenantDbContext { public string? CurrentTenantId => tenant.TenantId; protected override void OnModelCreating(ModelBuilder modelBuilder) { modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly); modelBuilder.ApplyIronNetMultiTenancy(this).ApplyIronNetConventions(); } }

- `string? CurrentTenantId { get; }`

## `IPersonalDataService`

KVKK/GDPR data subject requests over the DbContext: the right of access (`ExportAsync`) and the right to erasure (`EraseAsync`). Entities take part through [DataSubject] and [PersonalData].

- `Task<PersonalDataExport> ExportAsync(string subjectId, CancellationToken cancellationToken = default)`
- `Task<ErasureReport> EraseAsync(string subjectId, CancellationToken cancellationToken = default)`: Anonymizes (or deletes, [EraseByDeleting]) the subject's rows in one SaveChanges.

## `IWorkflowService`

- `StateChange<TState, TTrigger> Fire<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity, TTrigger trigger, string? comment = null) where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum`: Fires the trigger as the current user, adds the history row and raises `WorkflowStateChanged`. Nothing is saved: the handler's SaveChanges stores the new state, the history and the event together.
- `IReadOnlyList<TTrigger> Available<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity) where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum`: Triggers the current user may fire on the entity now.
- `Task<IReadOnlyList<WorkflowTransition>> HistoryAsync(string workflow, object entityId, CancellationToken cancellationToken = default)`: The transitions of one entity, oldest first.
