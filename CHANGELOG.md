# Changelog

## 1.2.0 (in progress)

### Fixed
- A brace-less `if` while adding the brute-force refusal metric would have refused every login; caught by the compiler's unreachable-code warning before the commit.
- An upload smaller than 4 KB skipped the size limit after the content check was added (caught by the tests before release).

### Added
- **Domain events and transactional outbox** (IronNet.Data): `entity.AddDomainEvent(new OrderPlaced(...))`; `UseIronNet()` writes the events to the `OutboxMessages` table in the same SaveChanges, `AddIronNetOutbox<TContext>()` publishes them through MediatR after the commit with retries, exponential backoff, dead-lettering, multi-instance locking and cleanup. Map the table with `modelBuilder.ApplyIronNetOutbox()`.
- **IronNet.BackgroundJobs**: persistent job queue (`IBackgroundJobQueue.EnqueueAsync / ScheduleAsync`), handlers (`IBackgroundJobHandler<TJob>`), recurring jobs with five-field cron and time zones (queued once per occurrence across instances), parallel workers, retries with backoff, dead letters, EF Core (`ApplyIronNetBackgroundJobs`) or in-memory storage.
- **IronNet.Mail.Templates**: `ITemplatedMailService` renders per-language HTML templates (`Templates/Mail/{lang}/{Name}.html`, `_layout.html`, optional `.txt`) with a logic-less template language (`{{ value }}`, `{{{ html }}}`, `{{#if}}`, `{{#unless}}`, `{{#each}}`), falls back to the default language, adds a plain-text part, and sends now or queues the mail as a background job with retries. `SmtpMailMessage.TextBody` for HTML mails with a text alternative.
- **Two-factor login** (IronNet.Security): `ITwoFactorService` — authenticator setup (secret + otpauth URI), codes accepted only once (replay protection), hashed one-time recovery codes, encrypted "remember this device" tokens bound to a security stamp. `[RequireTwoFactor]`, `[AllowWithoutTwoFactor]` and `TwoFactor:RequiredForRoles` enforced by `TwoFactorBehavior`; `ICurrentUserService.IsTwoFactorAuthenticated` ("amr" claim) and `GetClaim`.
- **Permission versions**: `IPermissionVersionService` + `PermissionVersionBehavior` (`pipeline.UsePermissionVersion`) — a token whose "pv" claim predates a role/permission change gets 401 and is renewed, so changes apply immediately. Language keys: `Exceptions.User.TwoFactorRequired`, `Exceptions.User.PermissionsChanged`.
- **IronNet.Webhooks**: HMAC-SHA256 signed webhooks (`X-Webhook-Signature: t=…,v1=…`, timestamp in the signature, several secrets during rotation), `IWebhookSender.SendAsync / QueueAsync` (background job with retries, secret stored encrypted, same `X-Webhook-Id` on retries), SSRF protection (https only, private/loopback/metadata addresses refused at connect time, no redirects), and verification of incoming webhooks with replay protection: `RequireWebhookSignature(...)` for minimal APIs, `[VerifyWebhookSignature(...)]` for controllers.
- **Upload content checks** (IronNet.Storage): the first bytes must match the extension (PNG, JPEG, PDF, Office, archives, media…), executables are refused under any name, text files may not contain binary data (`VerifyFileContent`). Virus scanning through `IFileScanner`, with a clamd implementation (`AddIronNetClamAv`). Keys: `Exceptions.Storage.ContentMismatch`, `Exceptions.Storage.Infected`.
- `IpAddressClassifier.IsPublic` in Core.
- **Client-side filtering and sorting** (IronNet.Core.Querying): `?filter=status eq 'Paid' and (total ge 100 or customer contains 'ltd')&sort=-createdAt,name` through an allow-list (`QueryFields<T>` or `[Filterable]` / `[Sortable]`); operators eq, ne, gt, ge, lt, le, contains, startswith, endswith, in, and/or/not, parentheses; typed values (numbers, dates, GUIDs, enums, null) sent as SQL parameters; length, condition and sort-field limits; `InvalidFilterException` (400) with the position of the error. `IFilterableRequest` for list queries.
- **Specifications** (`Specification<T>`): reusable criteria with includes, order, `IncludeDeleted`, `AsTracking`, `And` / `Or` / `Not`, `IsSatisfiedBy`; repository `ListAsync`, `FirstOrDefaultAsync`, `CountAsync`, `AnyAsync`, `PaginateAsync` (entity and projection) taking a specification (split queries when including).
- **Multi-tenancy**: `ITenantEntity`, `ITenantContext` (with `Use(tenantId)` for jobs), `ITenantDbContext` + `ApplyIronNetMultiTenancy(this)`: a named EF query filter per tenant entity (no tenant → no rows), TenantId stamped on insert, writing into or moving rows to another tenant throws, `AcrossTenants()` for host queries. The repository's `withDeleted` now lifts only the soft-delete filter. Cache, cache-removal and idempotency keys are prefixed with the tenant. New package **IronNet.MultiTenancy**: `AddIronNetMultiTenancy` / `UseIronNetMultiTenancy` resolve the tenant from a claim, header or subdomain; a token's tenant cannot be overridden (403); optional `ITenantValidator`; keys `Exceptions.Tenant.Invalid / Mismatch / NotFound / Required`.
- **Entity change history**: `[TrackChanges]` entities get an `EntityChange` row per insert, update, soft delete, restore and delete (fields with old/new values, user, tenant, time) in the same SaveChanges; `[SensitiveData]` values are masked, `[IgnoreChanges]` fields skipped, database-generated keys filled in. `UseIronNetChangeHistory(sp)`, `ApplyIronNetChangeHistory()`, `context.HistoryOf<T>(id)`.
- **Cloud storage**: new packages **IronNet.Storage.S3** (`AddIronNetS3Storage`; AWS or S3-compatible: MinIO, R2, Spaces) and **IronNet.Storage.Azure** (`AddIronNetAzureBlobStorage`). Same upload checks as local storage (shared `UploadValidator`: extension, size, content signature, virus scanners; content is staged and checked before it leaves the server), keys confined to a prefix. `IStorageService.GetUrlAsync` (presigned GET / SAS, optional download name), `CreateUploadAsync` (direct browser upload: presigned PUT / create-only SAS) and `ConfirmUploadAsync` (checks a direct upload, deletes it if it fails). `RemoteStorageService` base for other stores.
- **Telemetry**: `IronNetTelemetry` in Core (ActivitySource and Meter "IronNet", no OpenTelemetry dependency): request duration by request and outcome, outbox messages, background job runs and durations (with spans), webhook deliveries (with spans), security refusals, feature flag evaluations. New package **IronNet.Telemetry**: `AddIronNetTelemetry(configuration)` sets up OpenTelemetry traces and metrics for ASP.NET Core, HttpClient, the runtime and IronNet, OTLP export (grpc/http, headers), sampling, ignored paths, optional user/tenant tags. `IronNetDiagnostics` remains as an alias.
- **Feature flags**: `[FeatureGate("X")]` on requests (404 while off), `IFeatureFlags.IsEnabledAsync`, `IFeatureFlagManager` (list, set, reset at run time through ICacheService, so Redis spreads changes to every instance). Flags from `IronNet:FeatureFlags:Flags` with enabled switch, user list, roles, tenants, sticky percentage rollout and time window. `AddIronNetFeatureFlags(configuration)`; key `Exceptions.Feature.Disabled`.
- **IronNet.DataExchange**: CSV and Excel (xlsx) import/export without third-party packages. `IDataExporter.ExportAsync / ExportFileAsync` (also from `IAsyncEnumerable`, headers-only templates), `IDataImporter.ImportAsync<T>` returning valid rows and per-cell errors with row numbers. Columns from public properties, `[ExchangeColumn(Header, Order, Format, Required)]`, `[ExchangeIgnore]`; headers are language keys (translated on export, translation/key/property name accepted on import). CSV formula injection protection (`'` prefix, removed again on import), `;` / tab files detected, decimal-comma and local date formats read; xlsx with real numbers, dates and booleans, frozen bold header, inline strings (never formulas), long ids as text. Limits: rows, errors, cell length and file size, the last also on the inflated xlsx parts (zip bomb). `AddIronNetDataExchange(configuration)` (`IronNet:Services:DataExchange`); keys `Exceptions.Import.InvalidFile / TooLarge / CellTooLong / TooManyRows / MissingColumn / Required / InvalidValue`.
- **Localized validation messages** (IronNet.Behaviors): `app.Services.UseIronNetValidationLocalization()` takes FluentValidation's messages from the language files (`Validation.NotEmptyValidator`), falls back to FluentValidation's own translation of the request's language, and property names from `Validation.Properties.{Type}.{Property}` or `Validation.Properties.{Property}`. `ValidationBehavior` translates `.WithMessage("Validation.Some.Key")` with the rule's placeholders (`{PropertyName}`, `{ComparisonValue}`, `{PropertyValue}`…).

## 1.1.0

### Security
- **IP address:** `X-Forwarded-For` is trusted only from configured proxies (`IronNet:Services:Proxy`, loopback by default). Before, any client could pick its own IP and bypass rate limiting, brute-force protection and IP blacklists.
- **Localization:** the language code is validated against the existing language files. A crafted `Accept-Language` could read JSON files outside the `lang` folder and grow the cache without bound.
- **Storage:** paths outside `RootPath` are refused (`../` traversal), extensions are sanitized, executable / script / HTML / SVG uploads are blocked by default, and `MaxFileSizeBytes` (10 MB) is enforced while copying.
- **JWT:** refresh tokens are stored by their SHA-256 hash, rotation is atomic (two parallel refreshes can no longer both succeed), a reused token revokes the whole family, the signing algorithm is pinned to HS256 and secrets shorter than 32 bytes are refused.
- **Encryption:** AES-256-GCM (authenticated) with a `v2:` prefix and key rotation (`PreviousKeys`). Old AES-CBC values still decrypt.
- **Hashing:** Argon2id hashes use the PHC string format with their parameters, parameters are configurable, concurrent hashing is limited, and `NeedsRehash` tells when to upgrade a stored hash. Old hashes still verify.
- **API keys:** `[AllowApiKey]` no longer opens an endpoint by itself; the request must carry a key the application verified (`IApiKeyContext.MarkAuthenticated`).
- **Caching / idempotency:** `[Cacheable(PerUser = true)]` and per-user idempotency keys stop one user's response from being served to another. A duplicate request running at the same time gets 409 instead of executing twice.
- **SSH:** private-key authentication and host key verification (`HostKeyFingerprint`).
- **reCAPTCHA:** action and hostname checks; network failures no longer throw 500.
- **Correlation id:** client-supplied ids are validated before they reach logs and alert mails; alert mails are HTML-encoded.
- **Headers:** HSTS on HTTPS, optional CSP, `X-XSS-Protection: 0`, no `Server` header. `UseIronNetForceHttps` works behind a TLS-terminating proxy.

### Fixed
- `SqlInjectionGuardBehavior` silently deleted words like "select", "update", `;` and `--` from ordinary text. It now rejects only clear injection patterns (`SuspiciousInputException`) and never changes input.
- `XssSanitizationBehavior` HTML-encoded `&` and `<` in plain text (`Tom & Jerry` → `Tom &amp; Jerry`), skipped nested objects, lists and arrays, and could be bypassed with encoded payloads.
- Redis: `IncrementAsync` and `PullAsync` were not atomic, `RemoveByPrefixAsync` used `KEYS`/a single server and failed on clusters, `RememberAsync` let every request rebuild an expired value at once.
- `UnitOfWork.Dispose` disposed the DbContext owned by DI. `TransactionBehavior` now runs commands in one transaction with the EF execution strategy.
- `GetByIdAsync(enableTracking: false)` was ignored; paging without `orderBy` returned rows in an undefined order.
- `ExceptionHandlingMiddleware` sent one alert mail per failing request synchronously; now logged, throttled and sent in the background. Status codes come from `SafeException.StatusCode`; client aborts are not errors.
- `PaginationGuardBehavior` accepted page 0 and negative sizes.
- `RateLimitBehavior` reported the full ban length instead of the remaining time.
- SMTP: port 465 (implicit TLS) and servers without authentication work.
- GeoLocation: results are cached, private IPv6 ranges are skipped, timeouts no longer throw.
- `MaintenanceModeMiddleware` read Redis on every request; the status is now kept in memory for a few seconds and `ExemptPaths` stay available.

### Added
- `IronNet.Caching.Memory` (in-process `ICacheService`), `IronNet.Tests`.
- `AddIronNetBehaviors` (whole pipeline in the correct order) and `AddIronNetBehaviorOptions` (limits from configuration).
- `AuditLogBehavior` + `IAuditLogWriter`, `ITotpService`, `IApiKeyContext`.
- Exceptions: `NotFoundException` (404), `ConflictException` (409), `InvalidPaginationException`, `SuspiciousInputException`, `FileValidationException`; `SafeException.StatusCode`.
- Attributes: `[RateLimit]`, `[NoSanitize]`; `PerUser` on `[Cacheable]` / `[Idempotent]`; `Action` on `[RequireRecaptcha]`.
- Data: projection overloads, `BulkSoftDeleteAsync` / `BulkDeleteAsync`, `ExecuteInTransactionAsync`, `UseIronNet()` interceptor, `ApplyIronNetConventions()` (soft-delete filter, `IConcurrencyAware`).
- Health checks: `AddIronNetHealthChecks` / `MapIronNetHealthChecks`.
- `ErrorResponse.Status` and `ValidationErrors`; optional RFC 7807 Problem Details.
- Central package management, XML documentation in every package, NuGet metadata, CI.

### Upgrade notes
- An API-key verifier must call `IApiKeyContext.MarkAuthenticated(...)` after a successful check; without it `[AllowApiKey]` requests are treated as normal user requests.
- Register `CacheRemoveBehavior` before `TransactionBehavior` (or use `AddIronNetBehaviors`).
- Clients must send `page` and `size` ≥ 1.
- Behind a reverse proxy, list it in `IronNet:Services:Proxy:KnownProxies` / `KnownNetworks` and call `AddIronNetWeb(configuration)`.
- Uploads above 10 MB or with a blocked extension are refused; adjust `IronNet:Services:Storage`.
- New language keys: `Exceptions.Pagination.Invalid`, `Exceptions.Request.SuspiciousInput`, `Exceptions.Request.HttpsRequired`, `Exceptions.Idempotency.InProgress`, `Exceptions.ConcurrencyConflict`, `Exceptions.RefreshToken.Invalid`, `Exceptions.RefreshToken.Reused`, `Exceptions.Storage.ExtensionNotAllowed`, `Exceptions.Storage.FileTooLarge`.
- Existing refresh tokens, password hashes and encrypted values keep working and are upgraded on use.
