<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Core

## Registration

- `OptionsBuilder<T> AddIronNetOptions<T>(this IServiceCollection services, IConfiguration? configuration, string section)`: Binds `T` from `section` and, when it implements `IValidatedOptions`, validates it when the host starts. All problems of all IronNet options are reported together, each prefixed with its configuration path ("IronNet:Services:Jwt:Secret: is required.").

## `IAuditLogWriter`

Where the framework's AuditBehavior stores audit entries. The framework cannot know the application's audit table, so the application implements this single method (usually by adding an AuditLog entity through its repository) and registers it; AuditBehavior does the rest (attribute lookup, masking of [SensitiveData] properties, user/IP capture).

- `Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default)`: Persists one audit entry. Called after the request's handler succeeded. Should not throw for storage problems it can tolerate, because the user's action has already been carried out.

## `IAuditableRequest`

Implemented by commands that want to record an entity's state before and after being modified. The handler is responsible for populating both properties — typically by fetching the entity before mutating it, and capturing its state again afterward — since AuditBehavior has no way to know which entity/repository a given command touches.

- `object? PreviousState { get; set; }`: The entity's state immediately before this command modified it. Set by the handler; read by AuditBehavior after the handler completes. Left null for creation commands, where no "before" state exists.
- `object? CurrentState { get; set; }`: The entity's state immediately after this command modified it. Set by the handler; read by AuditBehavior after the handler completes. Populated for all actions, including creation.

## `ISubscriptions`

Plans, subscriptions and their periods.

- `IReadOnlyList<PlanDefinition> Plans { get; init; }`
- `PlanDefinition Plan(string code)`
- `Task<SubscriptionState> CurrentAsync(CancellationToken cancellationToken = default)`: The current owner's subscription (the default plan when none).
- `Task<SubscriptionState> GetAsync(string ownerId, CancellationToken cancellationToken = default)`
- `Task<SubscriptionState> StartAsync(string ownerId, string planCode, bool paid = false, string? gateway = null, string? externalId = null, CancellationToken cancellationToken = default)`: Starts (or replaces) the owner's subscription. With the plan's trial days it starts `Trialing`; a paid plan without a trial starts `Active` only when `paid` (after the first payment), otherwise `PastDue` until `RenewAsync`.
- `Task<SubscriptionState> RenewAsync(string ownerId, DateTime? paidUntil = null, CancellationToken cancellationToken = default)`: A paid renewal: the next period starts (or the trial/past-due one is settled).
- `Task<SubscriptionState> ChangePlanAsync(string ownerId, string planCode, bool atPeriodEnd = false, CancellationToken cancellationToken = default)`: Upgrades now (the period continues; usage carries over) or, with `atPeriodEnd`, switches when the period ends (downgrades).
- `Task<SubscriptionState> CancelAsync(string ownerId, bool immediately = false, CancellationToken cancellationToken = default)`: Cancels at the end of the period, or at once with `immediately`.
- `Task<SubscriptionState> MarkPastDueAsync(string ownerId, CancellationToken cancellationToken = default)`: A failed renewal payment: the subscription becomes `PastDue` (grace days apply).
- `Task<string?> FindOwnerAsync(string gateway, string externalId, CancellationToken cancellationToken = default)`: The owner whose subscription carries `externalId` (gateway webhooks).

## `IQuotas`

Metered limits of the current owner's plan.

- `Task<bool> HasFeatureAsync(string feature, CancellationToken cancellationToken = default)`
- `Task<QuotaUsage> UsageAsync(string metric, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<QuotaUsage>> UsagesAsync(CancellationToken cancellationToken = default)`: Usage of every metric the plan lists.
- `Task ConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)`: Uses `amount` of the metric or throws `QuotaExceededException`; atomic across instances.
- `Task<bool> TryConsumeAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)`
- `Task ReleaseAsync(string metric, long amount = 1, CancellationToken cancellationToken = default)`: Gives back usage (a deleted invoice, a failed export).

## `IUsageCounter`

The live count of a metric that is a number of things rather than a use per period, e.g. users or projects: `Metric => "Users"; CountAsync => db.Users.CountAsync()`. For such metrics a consume checks `count + amount ≤ limit` and records nothing.

- `string Metric { get; }`
- `Task<long> CountAsync(string ownerId, CancellationToken cancellationToken = default)`

## `ISubscriptionOwner`

Who a subscription belongs to: the tenant, or the user when the request has no tenant.

- `string? OwnerId { get; }`

## `IAuditable`

Defines audit tracking properties for entities that need to record creation and modification metadata.

- `DateTime CreatedAt { get; set; }`: Gets or sets the date and time when the entity was created.
- `DateTime UpdatedAt { get; set; }`: Gets or sets the date and time when the entity was last updated.

## `IConcurrencyAware`

Opt-in optimistic concurrency for an entity. Add the interface to an entity and call modelBuilder.ApplyIronNetConventions() (IronNet.Data): the stamp becomes a concurrency token and IronNetSaveChangesInterceptor renews it on every update. When two users edit the same row, the second SaveChanges fails with DbUpdateConcurrencyException, which ExceptionHandlingMiddleware answers with 409 instead of silently overwriting the first user's change. A Guid stamp is used instead of a SQL Server rowversion so it works the same on every database provider. Send the stamp to the client with the entity and back with the update command, then set it on the entity before saving (EF compares the original value).

- `Guid ConcurrencyStamp { get; set; }`

## `ISoftDelete`

- `bool IsDeleted { get; set; }`: Gets or sets a value indicating whether the entity has been soft-deleted. When set to `true`, the entity is treated as deleted without being physically removed from the data store.
- `DateTime? DeletedAt { get; set; }`: Gets or sets the date and time when the entity was deleted.

## `IRequestPreconditions`

The request's If-Match precondition (IronNet.Web reads it from the HTTP request). Call `Check` in an update or delete handler after loading the entity: the change goes ahead only if the client edited the version it is changing, otherwise 412 Precondition Failed.

- `string? IfMatch { get; }`: The raw If-Match header, null when the request has none.
- `void Check(object entity)`: Throws `PreconditionFailedException` when If-Match names another version of `entity`, and `PreconditionRequiredException` when If-Match is required but missing. Entities without `IConcurrencyAware` and calls outside an HTTP request pass.

## `IDomainEvent : INotification`

Something that happened in the domain and that other parts of the application react to ("OrderPlaced", "UserRegistered"). Raise it on an entity with `entity.AddDomainEvent(...)`; IronNet.Data stores it in the outbox in the same transaction as the entity change, and the outbox processor publishes it through MediatR after the commit. Handle it with an `INotificationHandler<TEvent>`. Events are serialized to JSON: keep them small, immutable records of plain values (ids, amounts), never entities or services. Delivery is at-least-once, so handlers must be idempotent (e.g. check whether the mail for this order was already sent).


## `IHasDomainEvents`

Implemented by entities that collect domain events until they are saved.

- `IReadOnlyCollection<IDomainEvent> DomainEvents { get; }`: Events raised since the entity was loaded or last saved.
- `void ClearDomainEvents()`: Called by IronNet.Data once the events were written to the outbox.

## `IIntegrationEvent : IDomainEvent`

An event for other services. Raised like a domain event (AddDomainEvent), stored in the outbox with the change that caused it, and sent to the message broker instead of in-process handlers when a bus is registered.


## `IMessageBus`

Sends integration messages to a broker (RabbitMQ, Azure Service Bus). Throw when the broker did not confirm.

- `Task PublishAsync(IntegrationMessage message, CancellationToken cancellationToken = default)`

## `IFeatureFlags`

Checks feature flags for the current user and tenant.

- `Task<bool> IsEnabledAsync(string feature, CancellationToken cancellationToken = default)`: True when `feature` is on for the caller; unknown features are off.

## `IFeatureFlagManager`

Changes flags at run time (admin panel); changes reach every instance through the cache.

- `Task<IReadOnlyList<FeatureFlag>> GetAllAsync(CancellationToken cancellationToken = default)`
- `Task<FeatureFlag?> GetAsync(string feature, CancellationToken cancellationToken = default)`
- `Task SetAsync(FeatureFlag flag, CancellationToken cancellationToken = default)`: Creates or replaces a flag; it overrides the one in configuration.
- `Task ResetAsync(string feature, CancellationToken cancellationToken = default)`: Removes the run-time override; the configured flag (if any) applies again.

## `IImpersonationAuditSink`

Where impersonation events go (audit table, SIEM…). Without one they are logged.

- `Task WriteAsync(ImpersonationEvent entry, CancellationToken cancellationToken)`

## `IApiKeyContext`

Per-request record of whether the caller proved itself with an API key. Written by the application's API key verification behavior, read by AuthorizationBehavior for requests marked [AllowApiKey]. Registered as scoped by AddIronNetWeb().

- `bool IsAuthenticated { get; }`: True once a valid API key was verified for the current request.
- `string? KeyId { get; }`: Identifier of the verified key (e.g. its prefix or id), for auditing. Null until authenticated.
- `void MarkAuthenticated(string keyId)`: Call after the supplied key has been verified. Never call it for a key that was only present but not checked.

## `IAsyncRepository<TEntity, TId> where TEntity : Entity<TId> where TId : notnull`

Generic data access for one entity type. Soft-deleted rows are hidden by the entity's global query filter unless `withDeleted` is true. Nothing is written to the database until IUnitOfWork.SaveChangesAsync (TransactionBehavior calls it for commands).

- `Task<bool> AnyAsync( bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default )`
- `Task<int> CountAsync( bool withDeleted = false, bool enableTracking = true, Expression<Func<TEntity, bool>>? predicate = null, CancellationToken cancellationToken = default )`
- `Task<TEntity?> GetByIdAsync( TId id, bool withDeleted = false, bool enableTracking = true, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default )`: Loads one entity by id. Tracked by default, so changes made to the returned entity are saved by the next SaveChanges; pass `enableTracking: false` for read-only use.
- `Task<TEntity?> GetSingleAsync( bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default )`
- `Task<IEnumerable<TEntity>> GetAllAsync( bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default )`
- `Task<List<TResult>> GetAllAsync<TResult>( Expression<Func<TEntity, TResult>> selector, bool withDeleted = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, CancellationToken cancellationToken = default )`: Same as `GetAllAsync` but returns only the columns the `selector` reads (SQL SELECT of those columns), e.g. `x => new ProductListItem(x.Id, x.Name)`. Use it for lists and lookups: whole entities with every column are not loaded. Results are never tracked.
- `Task<Paginate<TEntity, TId>> PaginateAsync( int page, int size, bool withDeleted = false, bool enableTracking = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default )`: One page of entities. Without `orderBy` the rows are ordered by CreatedAt descending, then Id, so a page never shows different rows on two calls (SQL gives no order otherwise).
- `Task<PaginateResponse<TResult>> PaginateAsync<TResult>( int page, int size, Expression<Func<TEntity, TResult>> selector, bool withDeleted = false, Expression<Func<TEntity, bool>>? predicate = null, Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>? orderBy = null, CancellationToken cancellationToken = default )`: One page projected through `selector` (only the selected columns are read). Same default ordering as the entity overload of PaginateAsync.
- `Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)`
- `Task<IEnumerable<TEntity>> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)`
- `Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)`
- `Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)`
- `Task<TEntity> DeleteAsync(TEntity entity, bool isPermanent = false, CancellationToken cancellationToken = default)`
- `Task<IEnumerable<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool isPermanent = false, CancellationToken cancellationToken = default)`
- `Task<TEntity> RestoreAsync(TEntity entity, CancellationToken cancellationToken = default)`
- `Task<IEnumerable<TEntity>> RestoreRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)`
- `Task<int> BulkSoftDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default)`: Soft-deletes every row matching `predicate` with a single UPDATE statement, without loading the rows. Runs immediately (not deferred to SaveChanges) but joins the current transaction, so inside a command it is still rolled back on failure. Change tracking, interceptors and [CacheRemove] keys based on single ids do not see these rows.
- `Task<int> BulkDeleteAsync(Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken = default)`: Permanently deletes every row matching `predicate` with a single DELETE statement (soft-deleted rows included), without loading them. Same immediacy rules as `BulkSoftDeleteAsync`.
- `Task<List<TEntity>> ListAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)`: Every entity matching `specification`, with its includes and order.
- `Task<TEntity?> FirstOrDefaultAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)`: The first matching entity, or null.
- `Task<int> CountAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)`
- `Task<bool> AnyAsync(Specification<TEntity> specification, CancellationToken cancellationToken = default)`
- `Task<Paginate<TEntity, TId>> PaginateAsync(Specification<TEntity> specification, int page, int size, CancellationToken cancellationToken = default)`: One page of the matching entities (default order: CreatedAt desc, then Id).
- `Task<PaginateResponse<TResult>> PaginateAsync<TResult>(Specification<TEntity> specification, int page, int size, Expression<Func<TEntity, TResult>> selector, CancellationToken cancellationToken = default)`: One page of the matching entities projected with `selector`.
- `Task<CursorPage<TEntity>> CursorPaginateAsync(string? cursor, int size, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, Func<IQueryable<TEntity>, IIncludableQueryable<TEntity, object>>? include = null, CancellationToken cancellationToken = default)`: One keyset (cursor) page: continues after `cursor` with a WHERE on the sort keys instead of OFFSET. Without `order`: CreatedAt descending, then Id descending.
- `Task<CursorPage<TResult>> CursorPaginateAsync<TResult>(string? cursor, int size, Expression<Func<TEntity, TResult>> selector, KeysetOrder<TEntity>? order = null, Expression<Func<TEntity, bool>>? predicate = null, bool withDeleted = false, CancellationToken cancellationToken = default)`: One keyset page projected through `selector`.

## `IBlindIndexer`

Keyed, deterministic hashes for looking up encrypted values. The key is separate from the encryption key, so rotating the encryption key does not change the indexes; without the key the hashes cannot be brute-forced from a list of likely values (unlike a plain SHA-256 of a phone number).

- `string Compute(string value, bool caseSensitive = false)`: The index of `value`: trimmed and, unless `caseSensitive`, upper-cased with the invariant culture first.

## `ICacheService`

Defines a technology-agnostic contract for caching operations, allowing the underlying cache provider (Redis, in-memory, etc.) to be swapped without affecting consuming code.

- `Task RemoveAsync(string key, CancellationToken cancellationToken = default)`: Removes the value associated with the specified key, if it exists.
- `Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)`: Removes all cached entries whose key starts with the given prefix (e.g. "categories:" removes "categories:page-1", "categories:page-2", etc.).
- `Task<bool> HasAsync(string key, CancellationToken cancellationToken = default)`: Determines whether a value exists for the specified key.
- `Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)`: Retrieves the value associated with the specified key, or `null` if no value exists.
- `Task<long> IncrementAsync(string key, long amount = 1, TimeSpan? expiration = null, CancellationToken cancellationToken = default)`: Atomically increments the integer value stored at the given key by the specified amount, creating the key with an initial value of `amount` if it doesn't already exist. If `expiration` is provided and the key did not previously exist, the expiration is applied to the newly created key.
- `Task<T?> PullAsync<T>(string key, CancellationToken cancellationToken = default)`: Retrieves the value associated with the specified key and immediately removes it from the cache. Returns `null` if no value exists.
- `Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)`: Stores a value under the specified key, optionally expiring it after the given duration. If no expiration is provided, the value persists until explicitly removed.
- `Task<T?> RememberAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)`: Retrieves the value for the given key if it exists; otherwise invokes `factory` to compute the value, stores it with the given expiration, and returns it.
- `Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default)`: Checks whether the underlying cache store is reachable.
- `Task<T?> RememberForeverAsync<T>(string key, Func<Task<T>> factory, CancellationToken cancellationToken = default)`: Retrieves the value for the given key if it exists; otherwise invokes `factory` to compute the value and stores it permanently (no expiration).
- `Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan expiration, CancellationToken cancellationToken = default)`: Stores `value` only if `key` does not exist yet, as one atomic operation (Redis: SET NX). Exactly one of several concurrent callers gets `true`, which makes it the building block for distributed locks ("only one request may run this"), single-use tokens and the idempotency guard. The default body is NOT atomic (check, then set) and exists only so older ICacheService implementations keep compiling; every implementation shipped with IronNet overrides it.

## `ICommand<out TResponse> : IRequest<TResponse>`

Marks a MediatR request as a command — an operation that changes state (create, update, delete). Used by TransactionBehavior to determine which requests require a SaveChangesAsync call after the handler completes. Queries should implement plain IRequest<T> instead, without this marker.


## `ICookieService`

Defines a contract for reading, writing, and removing HTTP cookies. Implementations depend on the current HTTP request/response context, making this service only usable within a web request pipeline.

- `string? Get(string key)`: Retrieves the value of the cookie with the given key, or `null` if no such cookie exists.
- `void Set(string key, string value, TimeSpan? expiration = null)`: Sets a cookie with the given key and value, optionally expiring after the specified duration. If no expiration is provided, the cookie is treated as a session cookie (removed when the browser closes).
- `void Remove(string key)`: Removes the cookie with the given key, if it exists.
- `bool Has(string key)`: Determines whether a cookie with the given key exists.

## `ICurrentUserService`

Provides access to the identity and claims of the user making the current request, resolved from the authenticated context (e.g. a validated JWT). Implementations depend on the current HTTP context, making this service only usable within a web request pipeline.

- `string? FamilyId { get; }`: Gets the refresh token family id of the current login, read from the access token's "fid" claim, or `null` if there is no authenticated user or the token was issued without this claim. Used on logout to revoke every refresh token issued for this login.
- `bool IsAuthenticated { get; }`: Gets a value indicating whether the current request has an authenticated user.
- `string? UserId { get; }`: Gets the identifier of the authenticated user, or `null` if there is no authenticated user for the current request.
- `bool IsInRole(string role)`: Determines whether the current user belongs to the given role.
- `bool HasPermission(string permission)`: Determines whether the current user holds the given permission, checked against "permission" type claims.
- `IReadOnlyCollection<string> Roles { get; }`: Gets all roles assigned to the current user, resolved from the authenticated token's role claims. Returns an empty collection if there is no authenticated user, or the user holds no roles.
- `IReadOnlyCollection<string> Permissions { get; }`: Gets all permissions assigned to the current user, resolved from the authenticated token's "permission" type claims. Returns an empty collection if there is no authenticated user, or the user holds no permissions.
- `string? GetClaim(string claimType)`: The first value of a claim of the current user (e.g. "pv"), or null. Default implementation returns null so existing implementations still compile.
- `bool IsTwoFactorAuthenticated { get; }`: True when the current token says the user passed a second factor ("amr" claim containing "mfa"). Default false.
- `string? ImpersonatorId { get; }`: The admin acting as this user, when the token is an impersonation token.
- `bool IsImpersonated { get; }`

## `IDbConnectionChecker`

Defines a contract for checking whether the database is reachable.

- `Task<bool> CheckAsync(CancellationToken cancellationToken = default)`: Sends a lightweight ping to the database and returns `true` if a response is received; otherwise `false`.

## `IEncryptionService`

Defines symmetric encryption and decryption operations for protecting sensitive string data (e.g. before persisting to a database).

- `string Encrypt(string value)`: Encrypts the given plain text value, returning a base64-encoded ciphertext that can be safely stored or transmitted as a string.
- `string Decrypt(string value)`: Decrypts a base64-encoded ciphertext previously produced by `Encrypt`, returning the original plain text value.

## `IGeoLocationService`

Defines a contract for resolving the geographic location of an IP address using an external GeoIP provider.

- `Task<GeoLocation?> LocateAsync(string ipAddress, CancellationToken cancellationToken = default)`: Resolves the geographic location for the given IP address. Returns `null` if the lookup fails or the IP cannot be resolved.

## `IHashService`

Defines a technology-agnostic contract for one-way hashing and verification of sensitive string values (most commonly passwords). Implementations are expected to use a slow, salted hashing algorithm (e.g. BCrypt, PBKDF2, Argon2) rather than a fast general-purpose hash function, so hashed values remain resistant to brute-force attacks.

- `string Hash(string value)`: Produces a salted hash of the given value. Each call is expected to generate a unique hash even for the same input, since a fresh random salt is used internally.
- `bool Verify(string value, string hash)`: Verifies whether the given plain-text value matches a previously produced hash.
- `bool NeedsRehash(string hash)`: Whether a stored hash was produced with older/weaker parameters than the current configuration (or in a legacy format). After a successful login, call it and, when true, store `Hash` of the password the user just typed; hashes are upgraded gradually without forcing a password reset. The default body returns false.

## `IHoneypotTrapHandler`

Invoked when a request hits a honeypot trap endpoint — a decoy route that no legitimate client ever calls. Implemented by the consuming application, since the actual action taken (logging, blacklisting the caller, alerting, etc.) depends on application-specific infrastructure that IronNet itself has no knowledge of. Takes plain primitives rather than HttpContext, so IronNet.Core stays free of any ASP.NET Core dependency.

- `Task OnTrapHitAsync(string ipAddress, string path, string? userAgent, CancellationToken cancellationToken)`: Called when a request reaches a trap endpoint. Implementations typically log the event and block the caller from making further requests.

## `IHttpHeaderService`

Provides access to the current HTTP request's headers, for behaviors that need to read a header not otherwise exposed by a more specific service (e.g. IIpService for IP-related headers).

- `string? GetHeader(string name)`

## `IIdempotentRequest`

Implemented by commands that support idempotent execution, carrying the client-supplied key used to detect and deduplicate retried requests.

- `string IdempotencyKey { get; }`

## `IIpService`

Defines a contract for reading client connection details from the current HTTP request, such as IP address and user agent. Implementations depend on the current HTTP context, making this service only usable within a web request pipeline.

- `string? GetIpAddress()`: Gets the IP address of the client making the current request. Accounts for reverse proxies/load balancers by checking the X-Forwarded-For header before falling back to the direct connection's remote address.
- `string? GetUserAgent()`: Gets the User-Agent header of the current request, describing the client's browser/device.

## `IJwtService`

Defines a contract for generating and validating JWT access tokens, and for managing refresh tokens used to obtain new access tokens without requiring the user to log in again.

- `string GenerateToken(IEnumerable<Claim> claims)`: Generates a signed JWT access token containing the given claims (e.g. user id, role), using the configured secret, issuer, and expiration settings.
- `string GenerateToken(IEnumerable<Claim> claims, TimeSpan lifetime)`: An access token with its own lifetime (impersonation, short-lived links). Older implementations use their default lifetime.
- `string GenerateRefreshToken()`: Generates a cryptographically random refresh token.
- `ClaimsPrincipal? ValidateToken(string token)`: Validates the given token and, if valid, returns its claims principal. Returns `null` if the token is invalid or expired.
- `Task StoreRefreshTokenAsync(string refreshToken, string userId, string familyId, CancellationToken cancellationToken = default)`: Persists the given refresh token for the specified user and adds it to the given family. The same family id must be placed in the access token's "fid" claim so the family can be revoked on logout. Expires automatically after the configured refresh token lifetime.
- `Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)`: Revokes the given refresh token, immediately invalidating it so it can no longer be exchanged for a new access token.
- `Task RevokeFamilyAsync(string familyId, CancellationToken cancellationToken = default)`: Revokes every refresh token in the given family and removes the family itself. Called on logout with the access token's "fid" claim, so only the current device's session is ended.
- `Task<(string UserId, string FamilyId, string NewRefreshToken)> RotateRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)`: Validates and rotates a refresh token: if valid and unused, marks it used, issues a new token in the same family, and returns the user id, the family id and the new token. If the token was already used before, the entire family is revoked and `RefreshTokenReuseException` is thrown.

## `ILocalizationService`

Defines a contract for retrieving localized text by key, supporting multiple languages and parameterized (format string) translations.

- `string CurrentLocale { get; }`: Gets the language code currently in effect for the current request/scope (e.g. "tr", "en"), used by the single-argument `Translate` overload. Defaults to the service's configured default language until explicitly set.
- `void SetLocale(string language)`: Sets the language code to use for the current request/scope, overriding the default. Typically called once per request by middleware that resolves the client's preferred language (e.g. from the Accept-Language header).
- `string Translate(string key, string language, params object[] args)`: Translates the given key into the specified language, optionally substituting the provided arguments into the translation (using standard composite formatting, e.g. "{0}").
- `string Translate(string key, params object[] args)`: Translates the given key using the current request's language (resolved from context, e.g. Accept-Language header or user preference).
- `bool IsSupported(string language)`: Whether a translation file exists for the language (e.g. "tr", "en"). RequestLocalizationMiddleware uses it to pick the first supported language from Accept-Language instead of trusting the header. The default body accepts everything, for older implementations.

## `IMailService`

Defines a technology-agnostic contract for sending emails, allowing the underlying provider (SMTP, SendGrid, etc.) to be swapped without affecting consuming code.

- `Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default)`: Sends the given email message, including any recipients (To/Cc/Bcc) and attachments specified on it.
- `Task<BulkSmtpMailResult> SendBulkAsync( IEnumerable<string> recipients, string subject, string body, int batchSize = 20, TimeSpan? delayBetweenBatches = null, bool isHtml = true, CancellationToken cancellationToken = default)`: Sends the same email to a large list of recipients by splitting them into smaller batches, with a configurable delay between each batch to avoid triggering provider rate limits or spam filters. A failure in one batch is recorded in the returned result and does not prevent subsequent batches from being sent.

## `IMaintenanceModeService`

Provides control over the application's maintenance mode state, checked by MaintenanceModeMiddleware on every request.

- `Task EnableAsync(MaintenanceResponse status, CancellationToken cancellationToken = default)`: Enables maintenance mode, storing the given status (message, reason, scheduled end time, etc.) so MaintenanceModeMiddleware can reject all subsequent requests with 503 and surface these details to callers. If `StartedAt` is not already set, it is populated with the current UTC time.
- `Task DisableAsync(CancellationToken cancellationToken = default)`: Disables maintenance mode, removing the stored status entirely so requests are processed normally again. Idempotent — calling this when maintenance mode is already off has no effect.
- `Task<MaintenanceResponse?> GetStatusAsync(CancellationToken cancellationToken = default)`: Retrieves the current maintenance status, if maintenance mode is enabled. Returns null when maintenance mode is off (no status has been stored, or it was previously disabled).

## `IPermissionVersionService`

Makes role and permission changes take effect immediately instead of when the access token expires. Put `GetVersionAsync`'s value into the token as the "pv" claim when issuing it; PermissionVersionBehavior rejects (401) a token whose "pv" is no longer current, and the client gets a new token with the new permissions through its refresh token.

- `Task<string> GetVersionAsync(string userId, CancellationToken cancellationToken = default)`: The value to store in the token's "pv" claim, e.g. "3.12".
- `Task InvalidateUserAsync(string userId, CancellationToken cancellationToken = default)`: Call after changing one user's roles or permissions.
- `Task InvalidateAllAsync(CancellationToken cancellationToken = default)`: Call after changing what a role may do: every user's token must be renewed.

## `IRandomStringService`

- `string GenerateNumeric(int length = 6)`: Generates a cryptographically secure random numeric code of the specified length. Suitable for OTP and verification codes sent via email or SMS.
- `string GenerateAlphanumeric(int length = 32)`: Generates a cryptographically secure random alphanumeric string of the specified length. Suitable for tokens, slugs, or short-lived identifiers.
- `string GenerateUrlSafe(int length = 32)`: Generates a cryptographically secure random string using only lowercase letters and digits. Suitable for URL-safe tokens and public identifiers.
- `string GeneratePassword(int length = 16)`: Generates a cryptographically secure random password containing uppercase, lowercase, digits, and special characters.

## `IRecaptchaService`

Defines a contract for verifying reCAPTCHA v3 tokens submitted by clients, used to distinguish genuine human interactions from automated bot traffic based on a confidence score rather than an explicit challenge.

- `Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default)`: Verifies the given reCAPTCHA v3 token against the provider's validation API and returns the resulting confidence score.

## `ISlugGenerator`

Defines a contract for converting arbitrary text into a URL-friendly slug (e.g. "Hello World" -> "hello-world").

- `string Generate(string value, int? maxLength = null, char separator = '-')`: Converts the given value into a URL-friendly slug.

## `ISshService`

Defines a contract for executing commands on a remote server over SSH. Connection details are supplied per call, allowing the same service to connect to different servers without reconfiguration.

- `Task<ISshSession> ConnectAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default)`: Opens a persistent SSH session for executing multiple commands without reconnecting each time. The caller is responsible for disposing the returned session once finished.
- `Task<SshCommandResult> ExecuteAsync(SshConnectionInfo connectionInfo, string command, CancellationToken cancellationToken = default)`: Opens a connection, executes a single command, and closes the connection automatically. Convenient for one-off commands where keeping the session open isn't needed.
- `Task<IReadOnlyList<SshCommandResult>> ExecuteManyAsync(SshConnectionInfo connectionInfo, IEnumerable<string> commands, CancellationToken cancellationToken = default)`: Opens a connection, executes multiple commands sequentially on the same session, and closes the connection automatically. More efficient than calling `ExecuteAsync` repeatedly, since only one connection is established.
- `Task<bool> TestConnectionAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default)`: Tests whether a connection can be successfully established with the given credentials, without executing any command.

## `IStorageService`

Defines a contract for saving, retrieving, and managing files on local disk storage. This service works purely with the local file system — no external cloud dependency (e.g. Azure Blob, S3) is involved.

- `Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)`: Saves the given file stream to storage under the specified new name.
- `Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)`: Retrieves the content of the file at the given location as a stream.
- `Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default)`: Deletes the file at the given location, if it exists. Does not throw if the file is already missing.
- `Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default)`: Determines whether a file exists at the given location.
- `Task<string?> GetUrlAsync(string fileLocation, TimeSpan expiresIn, string? downloadName = null, CancellationToken cancellationToken = default)`: A time-limited link to download the file directly from the store (S3 presigned GET, Azure SAS). Null for stores without such links (the local disk store: serve the file through the API or static files).
- `Task<UploadTarget?> CreateUploadAsync(string fileName, string newFileName, string? subFolder, TimeSpan expiresIn, CancellationToken cancellationToken = default)`: A URL for uploading one file directly from the browser; null when the store does not support it. Size and content are checked afterwards by `ConfirmUploadAsync`, so call it before using the file.
- `Task<FileResult> ConfirmUploadAsync(string fileLocation, string fileName, CancellationToken cancellationToken = default)`: Runs the upload checks (extension, size, content signature, virus scanners) on a file uploaded through `CreateUploadAsync`. A file that fails them is deleted and FileValidationException thrown.

## `ITemplatedMailService`

Sends mails from templates (IronNet.Mail.Templates). Templates live in files per language, so wording and design change without a deploy of code.

- `Task<RenderedMail> RenderAsync(string template, object? model, string? language = null, CancellationToken cancellationToken = default)`: Renders the template without sending it (previews, tests).
- `Task SendAsync(TemplatedMail mail, CancellationToken cancellationToken = default)`: Renders and sends now; SMTP failures surface to the caller.
- `Task<Guid> QueueAsync(TemplatedMail mail, DateTimeOffset? sendAt = null, CancellationToken cancellationToken = default)`: Queues the mail as a background job (requires AddIronNetBackgroundJobs): the request does not wait for SMTP and failed sends are retried. Returns the job id.

## `ITotpService`

Time-based one-time passwords (RFC 6238), the codes shown by Google Authenticator, Microsoft Authenticator, 1Password and similar apps. Used to build two-factor authentication: Enable: `GenerateSecret`, store it encrypted on the user, show `GetProvisioningUri` as a QR code. Confirm and log in: `Verify` the 6-digit code the user types.

- `string GenerateSecret(int byteLength = 20)`: Creates a new random shared secret, Base32 encoded (what authenticator apps expect).
- `string GenerateCode(string base32Secret, DateTimeOffset? timestamp = null)`: The code valid right now (or at `timestamp`) for the given secret.
- `bool Verify(string base32Secret, string code, int allowedDriftSteps = 1, DateTimeOffset? timestamp = null)`: Checks a code typed by the user, accepting `allowedDriftSteps` 30-second steps before and after now to tolerate clock drift. Comparison is constant-time. Callers should also remember the last accepted step per user to stop the same code being used twice.
- `string GetProvisioningUri(string issuer, string accountName, string base32Secret)`: The otpauth:// URI to render as a QR code, e.g. otpauth://totp/MyApp:ali%40example.com?secret=...&issuer=MyApp

## `ITwoFactorService`

The building blocks of a two-factor login (IronNet.Security). The application keeps the user's encrypted secret, recovery code hashes and a security stamp; this service does the cryptography and the replay checks. Typical flow: password OK → if 2FA is on, return "two factor required" (or skip it for a trusted device) → user sends a code → `VerifyCodeAsync` or `VerifyRecoveryCode` → issue the token with the "amr": "mfa" claim (and optionally a remember-device token). Protect the code endpoint with [IBruteForceProtectedRequest]: six digits can otherwise be guessed.

- `TwoFactorSetup BeginSetup(string issuer, string accountName)`
- `Task<bool> VerifyCodeAsync(string userId, string secret, string code, CancellationToken cancellationToken = default)`: Checks an authenticator code and records its time step, so the same code is accepted only once (a code seen over someone's shoulder cannot be reused). Requires ICacheService.
- `RecoveryCodeSet GenerateRecoveryCodes(int count = 10)`: Creates `count` recovery codes such as "K7PX-3MQD".
- `int VerifyRecoveryCode(string code, IReadOnlyList<string> hashes)`: Returns the index of the matching hash, or -1. The caller must remove that hash so the code cannot be used again.
- `string IssueRememberDeviceToken(string userId, string securityStamp, TimeSpan lifetime)`: An encrypted token for a "remember this device" cookie. It is bound to `securityStamp`: changing the stamp (password change, 2FA reset, "sign out everywhere") invalidates every remembered device.
- `bool IsDeviceRemembered(string? token, string userId, string securityStamp)`

## `IUnitOfWork : IDisposable`

Coordinates the work of multiple repositories by committing all pending changes within a single atomic transaction.

- `Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)`: Persists all pending changes tracked across repositories to the underlying data store.
- `Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)`: Runs `operation` inside one database transaction and saves the pending changes before committing. Every SaveChanges the operation makes itself is part of the same transaction, so a handler that saves twice (e.g. to get a generated id) is still all-or-nothing: if anything throws, everything is rolled back. The EF implementation runs through the provider's execution strategy, so it also works with EnableRetryOnFailure; on a transient failure the whole operation is executed again with a clean change tracker. The default body (for custom implementations) only runs the operation and saves, without a transaction.

## `IUserAgentService`

- `string? GetDeviceType(string? userAgent)`
- `string? GetBrowser(string? userAgent)`
- `string? GetOperatingSystem(string? userAgent)`

## `IBackgroundJob`

The data of one unit of background work ("send this report to this user"). It is serialized to JSON and stored until a worker runs it, so it must be a small record of plain values. The work itself lives in an `IBackgroundJobHandler`.


## `IBackgroundJobHandler<in TJob> where TJob : IBackgroundJob`

Runs jobs of type `TJob`. Resolved from a new DI scope for every run, so it can use scoped services (DbContext, repositories). A thrown exception schedules a retry; jobs may run more than once (after a crash or a retry), so keep handlers idempotent.

- `Task ExecuteAsync(TJob job, CancellationToken cancellationToken)`

## `IBackgroundJobQueue`

Adds jobs to the persistent queue.

- `Task<Guid> EnqueueAsync<TJob>(TJob job, DateTimeOffset? runAt = null, CancellationToken cancellationToken = default) where TJob : IBackgroundJob`: Queues `job` to run as soon as a worker is free, or at `runAt`. Returns the job id. The job is stored before this returns, so it survives a restart.
- `Task<Guid> ScheduleAsync<TJob>(TJob job, TimeSpan delay, CancellationToken cancellationToken = default) where TJob : IBackgroundJob`: Queues `job` to run after `delay`.

## `IDistributedLock`

A lock shared by every instance of the application (Redis), or by one process (memory, for development and tests). Use it where two requests or two servers must not run the same thing at once: decreasing stock, charging an order, a nightly job. await using var handle = await locks.AcquireAsync($"orders:{id}", TimeSpan.FromSeconds(30)); // ... the handle renews itself while the work runs; handle.Lost fires if it cannot.

- `Task<ILockHandle?> TryAcquireAsync(string name, TimeSpan lifetime, TimeSpan wait = default, CancellationToken cancellationToken = default)`: Takes the lock named `name`, waiting up to `wait` (zero: one attempt). Returns null when another holder keeps it. `lifetime` is how long the lock lives if this process dies; the handle renews it while it is held, so the work may take longer.

## `ILockHandle : IAsyncDisposable`

A held lock. Dispose it to release; only this holder's lock is released.

- `string Name { get; }`
- `long FencingToken { get; }`: A number that grows with every acquisition of this name. Store it with the data the lock protects and refuse writes with a smaller one: a holder that paused (GC, network) past its lifetime can then no longer overwrite the work of the next holder.
- `CancellationToken Lost { get; }`: Cancelled when the lock could not be renewed and may be held by someone else.
- `Task<bool> ExtendAsync(CancellationToken cancellationToken = default)`: Extends the lock now; false when it is no longer held.

## `ISmsSender`

Sends text messages. Throws `MessagingException` when the provider refuses, so a job can retry.

- `Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default)`

## `IPushSender`

Sends push notifications. Throws `MessagingException` when nothing could be sent for a reason other than dead tokens.

- `Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken = default)`

## `IExchangeRateProvider`

A source of exchange rates (a central bank, a market data service).

- `Task<ExchangeRateTable?> GetRatesAsync(DateOnly? date = null, CancellationToken cancellationToken = default)`: The bulletin of `date`, or of the last day before it with one (weekends, holidays); null `date` = the latest. Null when nothing could be found.

## `IExchangeRates`

Converts amounts with the registered `IExchangeRateProvider`.

- `Task<decimal> GetRateAsync(string from, string to, DateOnly? date = null, CancellationToken cancellationToken = default)`: Units of `to` for one `from`. Throws `ExchangeRateUnavailableException` when unknown.
- `Task<Money> ConvertAsync(Money money, string currency, DateOnly? date = null, CancellationToken cancellationToken = default)`: `money` in `currency`, rounded to its minor unit.

## `ITenantEntity`

An entity that belongs to one tenant (customer/organization) of a multi-tenant application. With ApplyIronNetMultiTenancy every query on it is filtered to the current tenant, and new rows get the current tenant's id automatically: handlers never write "where TenantId == ...".

- `string TenantId { get; set; }`: Set by the framework on insert; cannot be changed afterwards.

## `ITenantContext`

The tenant of the current request or job. Filled by the tenant middleware (claim, header or subdomain; see AddIronNetMultiTenancy); background work that runs for a tenant sets it with `Use`.

- `string? TenantId { get; }`: The current tenant's id; null when the request has no tenant.
- `bool HasTenant { get; }`
- `IDisposable Use(string? tenantId)`: Switches to `tenantId` until the returned scope is disposed, e.g. in a job that processes each tenant in turn: `using (tenantContext.Use(tenant.Id)) { ... }`

## `IValidatedOptions`

Options that can tell what is wrong with them. Checked once at startup (ValidateOnStart), so a missing JWT secret or a zero worker count stops the application with a clear message instead of failing on the first request.

- `IEnumerable<string> Validate()`: Problems as "Property: what is wrong"; empty when the options are usable.

## `IPagedRequest`

The contract PaginationGuardBehavior checks: a request that asks for one page of a list. Implement it directly on records or on requests that already have a base class; otherwise derive from `IPaginatedRequest`.

- `int Page { get; }`: 1-based page number.
- `int Size { get; }`: Items per page; capped by PaginationOptions.MaxPageSize.

## `ICursorPagedRequest`

A request paged by cursor: `Cursor` is the previous page's NextCursor (empty for the first page).

- `string? Cursor { get; }`
- `int Size { get; }`

## `IFilterableRequest`

A list query that accepts client-side filtering and sorting: `?filter=status eq 'Active' and price gt 100&sort=-createdAt,name`. Apply both with `QueryFields<T>` (Filter/Sort) or the repository's PaginateAsync(predicate, orderBy).

- `string? Filter { get; }`: Filter expression; null or empty = no filter.
- `string? Sort { get; }`: Comma-separated fields, "-" prefix for descending; null = default order.

## `IRecaptchaRequest`

Implemented by requests marked with RequireRecaptchaAttribute, so RequireRecaptchaBehavior can read the client's reCAPTCHA token without knowing the concrete request type.

- `string RecaptchaToken { get; }`

## `ISaga`

Non-generic view used by the runner.

- `Type DataType { get; }`
- `SagaPlan Plan()`

## `ISagaRunner`

- `Task<Guid> StartAsync<TSaga>(object data, string? correlationKey = null, CancellationToken cancellationToken = default) where TSaga : ISaga`: Starts `TSaga` with `data`. The saga is added to the DbContext and saved with the current command's transaction (outside a command, call IUnitOfWork.SaveChangesAsync), so it starts only if the command commits. `correlationKey` (e.g. the order id) finds it later and refuses a second saga of the same type with the same key.
- `Task SignalAsync(Guid sagaId, string signal, object? payload = null, CancellationToken cancellationToken = default)`: Delivers a signal that a WaitFor step waits for. Saved like StartAsync.
- `Task<bool> SignalAsync<TSaga>(string correlationKey, string signal, object? payload = null, CancellationToken cancellationToken = default) where TSaga : ISaga`: Delivers a signal to the saga of `TSaga` with the correlation key; false when there is none.
- `Task<SagaState?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default)`

## `ISearchIndex<TDocument> where TDocument : class`

Full-text search over documents of one type: products by name and description, users by name and e-mail. The provider (in memory, Meilisearch) is chosen in configuration; the code only sees this interface.

- `Task IndexAsync(IEnumerable<TDocument> documents, CancellationToken cancellationToken = default)`: Adds or replaces documents (by their key).
- `Task RemoveAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)`
- `Task<SearchResult<TDocument>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default)`: Every word of the text must match (the last one as a prefix, for search-as-you-type); fields with a higher weight rank first. Results hold the key and the indexed fields only: load the entity for the rest.
- `Task ReindexAsync(IAsyncEnumerable<TDocument> documents, CancellationToken cancellationToken = default)`: Removes everything and indexes `documents` again (recovery, first setup).

## `IBruteForceProtectedRequest`

- `string LoginIdentifier { get; }`

## `ISessionService`

"Where am I signed in?": lists a user's sessions and signs devices out. Sessions are recorded by the JWT service when refresh tokens are stored and rotated.

- `Task<IReadOnlyList<UserSession>> ListAsync(string userId, CancellationToken cancellationToken = default)`: Active sessions, most recently used first; `IsCurrent` marks the caller's.
- `Task<bool> RevokeAsync(string userId, string sessionId, CancellationToken cancellationToken = default)`: Signs one device out. Returns `false` when the session does not belong to the user.
- `Task<int> RevokeOthersAsync(string userId, string? keepSessionId, CancellationToken cancellationToken = default)`: Signs out every device except `keepSessionId` (usually the current one). Returns how many were revoked.
- `Task<int> RevokeAllAsync(string userId, CancellationToken cancellationToken = default)`: Signs out every device, e.g. after a password change.

## `IRuntimeSettings`

Configuration values changed while the application runs (an admin panel, not a redeploy). Overrides are stored in the database and placed on top of appsettings and environment variables, so `IConfiguration`, `IOptionsMonitor<T>` and `IOptionsSnapshot<T>` see them; a singleton `IOptions<T>` keeps its startup value.

- `string? Get(string key)`: The effective value: the override if there is one, otherwise the configuration.
- `T? Get<T>(string key, T? fallback = default)`: The effective value converted to `T`.
- `IReadOnlyDictionary<string, RuntimeSettingValue> Overrides { get; }`: The overrides stored in the database, by configuration key.
- `Task SetAsync(string key, string? value, CancellationToken cancellationToken = default)`: Stores an override, or removes it when `value` is null. The key must be allowed (AllowedKeys, never secrets), and options bound to that section must still be valid with the new value.
- `Task RefreshAsync(CancellationToken cancellationToken = default)`: Reads the overrides again (other instances changed them).

## `ISshSession : IDisposable`

Represents an open SSH session, allowing multiple commands to be executed without reconnecting for each one. Dispose to close the underlying connection.

- `bool IsConnected { get; }`
- `Task<SshCommandResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)`: Executes a command on this already-open session.

## `IFileScanner`

Scans uploaded files (e.g. ClamAV). IStorageService runs every registered scanner after a file was written and deletes the file when one reports a threat.

- `Task<FileScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default)`

## `IHasState<TState> where TState : struct, Enum`

An entity whose life is a set of states (Draft, Pending, Approved…).

- `TState State { get; set; }`
