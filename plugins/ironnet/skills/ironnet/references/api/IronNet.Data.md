<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Data

## Registration

- `ModelBuilder ApplyIronNetBilling(this ModelBuilder modelBuilder)`: Maps "Subscriptions" and "QuotaUsages". Call in OnModelCreating, then add a migration.
- `IServiceCollection AddIronNetBilling<TContext>(this IServiceCollection services, IConfiguration? configuration)`: Plans, subscriptions and quotas (options "IronNet:Services:Billing"): `ISubscriptions`, `IQuotas`, the pipeline's [RequiresPlanFeature] / [ConsumesQuota] and a background service that ends trials, past-due and cancelled subscriptions. Requires `ApplyIronNetBilling()` in the model. Register live counters with `services.AddScoped<IUsageCounter, UserCounter>()`.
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
