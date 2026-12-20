<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Packages, setup and configuration

## Packages

| Package | What it gives you |
|---|---|
| `IronNet.BackgroundJobs` | Persistent, delayed and recurring (cron) jobs with retries |
| `IronNet.Core` | Contracts: entities, `ICommand<T>`, exceptions, attributes, service interfaces, paging types |
| `IronNet.Behaviors` | MediatR behaviors and `AddIronNetBehaviors` |
| `IronNet.Data` | `AsyncRepository`, `UnitOfWork`, EF Core conventions and interceptor |
| `IronNet.Caching.Redis` / `IronNet.Caching.Memory` | `ICacheService` on Redis / in process |
| `IronNet.Jwt` | Access tokens and rotating refresh tokens |
| `IronNet.Security` | Argon2id hashing, AES-256-GCM encryption, TOTP |
| `IronNet.Localization` | JSON language files (`lang/{code}.json`) |
| `IronNet.Mail.Templates` | Per-language mail templates, layouts, queued sending |
| `IronNet.Middleware` | Exception handling, security headers, HTTPS, correlation id, maintenance mode, honeypot, health checks |
| `IronNet.Web` | Current user, client IP (proxy aware), cookies, headers, user agent |
| `IronNet.Telemetry` | OpenTelemetry traces and metrics with OTLP export |
| `IronNet.Storage.S3`, `IronNet.Storage.Azure` | IStorageService on S3 (MinIO, R2…) or Azure Blob, presigned URLs |
| `IronNet.MultiTenancy` | Tenant of each request from a claim, header or subdomain |
| `IronNet.DataExchange` | CSV and Excel import/export with row errors and injection protection |
| `IronNet.BackgroundJobs.Hangfire` | IronNet jobs and handlers on Hangfire (storage, retries, dashboard) |
| `IronNet.Testing` | Test host that runs requests through the real pipeline, with fakes for user, clock, mail, jobs, storage |
| `IronNet.Authentication` | External logins (Google, Microsoft, GitHub, OIDC) with PKCE, and passkeys (WebAuthn) |
| `IronNet.Messaging.RabbitMq`, `IronNet.Messaging.AzureServiceBus` | Integration events between services: outbox to broker, inbox on the consumer |
| `IronNet.Messaging` | SMS (Netgsm, İleti Merkezi, Twilio) and push (Firebase Cloud Messaging) |
| `IronNet.Http` | Retries, timeouts and a circuit breaker for every outgoing `HttpClient`; correlation id propagation |
| `IronNet.Versioning` | API versions (URL, header, query), deprecation and sunset headers, 410 for retired versions |
| `IronNet.Search` | Full-text search: in-memory index or Meilisearch, weighted fields, filters, sync from EF Core |
| `IronNet.Imaging` | Images without EXIF/GPS, orientation applied, resize, thumbnails, WebP/JPEG/PNG (SkiaSharp) |
| `IronNet.Reports` | Reports defined in code: download, or subscribe on a cron schedule and get them by e-mail (CSV/Excel) |
| `IronNet.OpenApi` | OpenAPI operations show each request's permissions, roles, rate limit, 2FA, API key, idempotency and cache |
| `IronNet.Notifications` | Notification center: in-app list and read state, preferences, SignalR, e-mail/SMS/push fan-out |
| `IronNet.Turkiye` | TCKN, VKN, IBAN, mobile and plate checks (FluentValidation), the 81 provinces, amounts in Turkish words, TCMB exchange rates |
| `IronNet.Payments` | iyzico, PayTR and Stripe hosted payment pages: checkout, verified callbacks, refunds |
| `IronNet.EInvoice` | e-Fatura / e-Arşiv, e-İrsaliye and e-SMM in UBL-TR 1.2, totals to the kuruş, checks before sending, integrator abstraction |
| `IronNet.Secrets.Vault` | HashiCorp Vault KV v2 as a configuration source (token, AppRole, Kubernetes; reload) |
| `IronNet.Secrets.AzureKeyVault` | Azure Key Vault as a configuration source (managed identity, per-app prefix, reload) |
| `IronNet.Shipping` | Cargo with Yurtiçi, Aras, MNG and Sürat: create, cancel, track with one status set |
| `IronNet.AI` | Claude, OpenAI and Ollama behind `IChatClient`; ask, extract, summarize, classify, translate; semantic search and answers from your records |
| `IronNet.EInvoice.Integrators` | İzibiz, Uyumsoft, eLogo and Sovos (Foriba) as `IEInvoiceProvider` |
| `IronNet.Documents` | PDF documents in code (tables across pages, columns, boxes, images, QR codes; Turkish fonts embedded as subsets) and the printable e-Fatura / e-Arşiv view |
| `IronNet.Webhooks` | Signed outgoing webhooks with retries and SSRF protection, incoming signature checks |
| `IronNet.Storage`, `IronNet.Mail.Smtp`, `IronNet.Recaptcha`, `IronNet.GeoLocation`, `IronNet.Ssh`, `IronNet.Utilities` | As named |

## Quick start

```csharp
// Program.cs
builder.Services.AddIronNetWeb(builder.Configuration);
builder.Services.AddIronNetLocalization(builder.Configuration);
builder.Services.AddIronNetRedisCache(builder.Configuration);   // or AddIronNetMemoryCache()
builder.Services.AddIronNetJwt(builder.Configuration);
builder.Services.AddIronNetSecurity(builder.Configuration);
builder.Services.AddIronNetSmtpMail(builder.Configuration);
builder.Services.AddIronNetMiddleware(builder.Configuration);
builder.Services.AddIronNetBehaviorOptions(builder.Configuration);
builder.Services.AddIronNetHealthChecks();

builder.Services.AddDbContext<AppDbContext>(options => options
    .UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure())
    .UseIronNet());                                             // timestamps, soft delete, concurrency stamp
builder.Services.AddScoped<IUnitOfWork, UnitOfWork<AppDbContext>>();
builder.Services.AddScoped<IDbConnectionChecker, DbConnectionChecker<AppDbContext>>();

builder.Services.AddValidatorsFromAssembly(typeof(Program).Assembly);
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssembly(typeof(Program).Assembly);
    cfg.AddIronNetBehaviors(pipeline =>
    {
        pipeline.Authentication.Add(typeof(ApiKeyVerificationBehavior<,>)); // your own, optional
    });
});

var app = builder.Build();
app.UseIronNetExceptionHandling();
app.UseIronNetCorrelationId();
app.UseIronNetRequestLocalization();
app.UseIronNetSecurityHeaders();
app.UseIronNetForceHttps();
app.UseAuthentication();
app.UseAuthorization();
app.UseIronNetMaintenanceMode();
app.MapIronNetHealthChecks("/health");                          // /health/live, /health/ready
app.MapControllers();
```

```csharp
// AppDbContext
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    modelBuilder.ApplyIronNetConventions();  // soft-delete filter where none is declared
}
```

## Configuration

All sections live under `IronNet:Services` unless noted.

| Section | Keys (defaults) |
|---|---|
| `Proxy` | `KnownProxies` (`127.0.0.1`, `::1`), `KnownNetworks` (CIDR), `IgnoreForwardedHeaders` |
| `Jwt` | `Secret` (≥ 32 bytes), `Issuer`, `Audience`, `ExpirationInMinutes` (60), `RefreshTokenExpirationInDays` (7) |
| `Encryption` | `Key` (32-byte Base64 or a passphrase), `PreviousKeys` |
| `Hashing` | `MemorySizeKb` (65536), `Iterations` (4), `DegreeOfParallelism` (4), `MaxConcurrentHashes` |
| `Localization` | `LanguageFilesPath` (`lang`), `DefaultLanguage` (`en`) |
| `Storage` | `RootPath`, `IsSaveWithExtension`, `MaxFileSizeBytes` (10 MB), `AllowedExtensions`, `BlockedExtensions`, `VerifyFileContent` (true) |
| `Telemetry` | `ServiceName`, `Environment`, `OtlpEndpoint`, `OtlpProtocol` (grpc), `OtlpHeaders`, `SamplingRatio` (1), `IncludeUser`, `IgnoredPaths` |
| `FeatureFlags` | `Flags:{Name}`: `Enabled`, `Percentage`, `Users`, `Roles`, `Tenants`, `StartsAt`, `EndsAt` |
| `S3` | `BucketName`, `Region`, `ServiceUrl`, `ForcePathStyle`, `AccessKey`, `SecretKey`, `KeyPrefix` (uploads) |
| `AzureBlob` | `ConnectionString`, `ContainerName` (uploads), `CreateContainer`, `KeyPrefix` |
| `MultiTenancy` | `Sources` (Claim, Header), `ClaimType` (tenant_id), `HeaderName` (X-Tenant), `RootDomain`, `RequireTenant`, `ExcludedPaths` |
| `Webhooks` | `TimeoutSeconds` (10), `AllowPrivateNetworks`, `AllowHttp`, `ToleranceSeconds` (300) |
| `ClamAv` | `Host`, `Port` (3310), `TimeoutSeconds`, `FailOpen` |
| `Mail` | `Host`, `Port` (587; 465 = implicit TLS), `Username`, `Password`, `FromEmail`, `FromName`, `UseSsl`, `TimeoutSeconds` |
| `Recaptcha` | `SecretKey`, `MinimumScore` (0.5), `AllowedHostnames` |
| `Turnstile` | `SecretKey`, `AllowedHostnames` |
| `HCaptcha` | `SecretKey`, `SiteKey`, `AllowedHostnames` |
| `Redis` | `ConnectionStringName` (`RedisServer`), `KeyPrefix`, `StampedeWaitMilliseconds` |
| `GeoLocation` | `ApiKey`, `CacheMinutes` (360), `TimeoutSeconds` (3) |
| `ExceptionHandling` | `NotifyOnUnhandledException`, `AlertRecipientEmail`, `ApplicationName`, `AlertThrottleMinutes` (10), `UseProblemDetails` |
| `MaintenanceMode` | `ExemptRoles`, `ExemptPaths` (`/health`), `StatusCacheSeconds` (5) |
| `SecurityHeaders` | `HstsMaxAgeDays` (365), `HstsIncludeSubDomains`, `ContentSecurityPolicy`, `ContentSecurityPolicyExemptPaths` |
| `Outbox` | `BatchSize` (50), `PollingIntervalSeconds` (5), `MaxAttempts` (10), `LockSeconds` (60), `RetentionDays` (7) |
| `BackgroundJobs` | `WorkerCount` (4), `BatchSize` (20), `PollingIntervalSeconds` (5), `MaxAttempts` (5), `LockSeconds` (300), `RetentionDays` (7) |
| `MailTemplates` | `TemplatesPath` (`Templates/Mail`), `DefaultLanguage` (`en`), `LayoutName` (`_layout`), `CacheTemplates` (true), `Globals` |
| `Cookie`, `Claims` | Cookie defaults; claim types read by `ICurrentUserService` |
| `IronNet:Behaviors:*` | `TwoFactor` (`RequiredForRoles`), `RateLimit`, `BruteForce`, `Pagination` (`MaxPageSize` 100), `Performance` (`SlowRequestThresholdMs` 500) |

Settings are checked when the application starts: a missing JWT secret, an SMTP port of 70000 or a
zero worker count stops the host with every problem listed by its configuration path. Use
`services.AddIronNetOptions<MyOptions>(configuration, "My:Section")` with `IValidatedOptions` for your own.

Secrets belong in environment variables or a secret store
(`IronNet__Services__Jwt__Secret=...`), not in `appsettings.json`.

## Secret vaults

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddIronNetVault();           // HashiCorp Vault (IronNet.Secrets.Vault)
builder.Configuration.AddIronNetAzureKeyVault();   // or Azure Key Vault (IronNet.Secrets.AzureKeyVault)
// then AddIronNet…(builder.Configuration) as usual: the secrets are ordinary configuration keys
```

```json
"IronNet": {
  "Vault": {
    "Address": "https://vault.example.com:8200", "Auth": "AppRole", "RoleId": "…",
    "Secrets": [ { "Path": "orders/production" }, { "Path": "shared/rabbitmq", "Prefix": "IronNet:Services:RabbitMq" } ],
    "ReloadIntervalSeconds": 300
  },
  "AzureKeyVault": { "VaultUri": "https://orders-kv.vault.azure.net/", "Prefix": "orders-" }
}
```

Both read their own settings from the configuration added before them (appsettings, environment variables),
so call them right after `CreateBuilder` and before anything reads options. Their values join the configuration;
command-line arguments and sources added later still win.

**Vault** (KV v2, no third-party packages): `Auth` is `Token` (`Token` or `VAULT_TOKEN`), `AppRole` (`RoleId`,
`SecretId`, or `VAULT_ROLE_ID` / `VAULT_SECRET_ID`) or `Kubernetes` (`Role`, the pod's service account token).
`Address` falls back to `VAULT_ADDR`, `Namespace` (Enterprise / HCP) to `VAULT_NAMESPACE`. A secret's keys are
configuration keys (`IronNet:Services:Jwt:Secret` or `IronNet__Services__Jwt__Secret`), or short names under
`Prefix`. Nested JSON is flattened like appsettings. Later secrets win over earlier ones. A token from a login is renewed by logging in again
before it expires, and after a 403. With `ReloadIntervalSeconds`, changed values raise the reload token
(`IOptionsMonitor`, runtime settings), and a failed reload keeps the old values (`OnReloadError`). At startup an
unreachable Vault is retried for a few seconds, then stops the host unless `Optional` is set. Error messages name the path but never the token.

**Azure Key Vault**: `DefaultAzureCredential` (managed identity in Azure, `az login` on a developer machine)
or a service principal (`TenantId`, `ClientId`, `ClientSecret`), or `ManagedIdentityClientId` for a
user-assigned identity. Secret names cannot contain `:`, so `--` stands for it:
`orders-IronNet--Services--Jwt--Secret` → `IronNet:Services:Jwt:Secret`. Only names starting with `Prefix`
are loaded, so several applications or environments can share a vault. Disabled secrets are skipped. Without a `VaultUri` nothing is
added, so development keeps using user secrets.

## Language keys

Messages are translated through `ILocalizationService`; the keys IronNet uses are listed in
[CHANGELOG.md](CHANGELOG.md) (upgrade notes) and in the Web API template's `lang/*.json`.
