# IronNet guide

Building blocks for secure .NET 10 Web APIs built with MediatR and EF Core: a request pipeline
(authorization, validation, rate limiting, caching, transactions, auditing, input guards),
repositories with soft delete and paging, JWT with refresh-token rotation, Redis or in-memory
caching, localization, storage, mail, encryption, hashing and middleware.

Every package depends only on `IronNet.Core`; install just the ones you need, or the `IronNet`
meta package for all of them.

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

## The request pipeline

`AddIronNetBehaviors` registers the behaviors in this order (outermost first):

1. **Performance** – logs slow requests, emits an `Activity` ("IronNet" source).
2. **RateLimit** – per request type and client IP; `[SkipRateLimit]`, `[RateLimit(30, 60)]`.
3. **BruteForceProtection** – per login identifier (`IBruteForceProtectedRequest`).
4. **RequireRecaptcha** – `[RequireRecaptcha(Action = "login")]` + `IRecaptchaRequest`. The provider is chosen at
   registration: `AddIronNetRecaptcha`, `AddIronNetTurnstile` (Cloudflare) or `AddIronNetHCaptcha`; hCaptcha has
   no actions, so `Action` is not checked with it.
5. Your authentication behaviors, **Authorization** (`[AllowAnonymousRequest]`, `[RequireRole]`,
   `[RequirePermission]`, `[AllowApiKey]`), **UserVerification**, your post-authentication behaviors,
   **FeatureGate** and **PlanFeature** (`[RequiresPlanFeature("Exports")]`, 402; see [Plans and quotas](#plans-subscriptions-and-quotas)).
6. **XssSanitization** and **SqlInjectionGuard** – see below.
7. **PaginationGuard** – `Page`/`Size` ≥ 1, `Size` ≤ `MaxPageSize`.
8. **Validation** – FluentValidation.
   **SingleInstance** (`[SingleInstance("orders:{OrderId}")]`) – one request per key at a time, see
   [Distributed locks](#distributed-locks).
9. **Idempotency** (`[Idempotent]` + `IIdempotentRequest`) and **Caching** (`[Cacheable("Orders:{Page}", PerUser = true)]`).
10. **AuditLog** (opt-in, `[AuditLog]` + your `IAuditLogWriter`) and **CacheRemove** (`[CacheRemove]`).
11. **Transaction** – every `ICommand<T>` runs in one transaction and is saved after the handler.
12. **Quota** (`[ConsumesQuota("Invoices")]`, 402) – inside the transaction, so a failed command uses nothing.

Handlers never call `SaveChangesAsync`; repositories never save either.

### Input guards

- `XssSanitizationBehavior` removes HTML from every string of the request, including nested
  objects, lists and string arrays. `[AllowedHtml("b", "i")]` keeps the listed tags,
  `[NoSanitize]` and `[SensitiveData]` skip a property. Plain text such as `Tom & Jerry` is untouched.
- `SqlInjectionGuardBehavior` rejects (`SuspiciousInputException`, 400) only clear injection
  patterns – `' OR 1=1`, `UNION SELECT`, `; DROP TABLE`, `WAITFOR DELAY`… It never rewrites input.
  It is a tripwire; parameterized queries (EF Core) are the actual defence.

### API keys

`[AllowApiKey]` lets a request skip user authorization **only** when an application behavior
verified a key for it:

```csharp
// after checking the X-Api-Key header against your store
_apiKeyContext.MarkAuthenticated(apiKey.Prefix);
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

## Background jobs

```csharp
public record SendInvoice(Guid OrderId) : IBackgroundJob;

public class SendInvoiceHandler(IMailService mail) : IBackgroundJobHandler<SendInvoice>
{
    public Task ExecuteAsync(SendInvoice job, CancellationToken ct) => ...;
}

await _jobs.EnqueueAsync(new SendInvoice(order.Id));                  // as soon as possible
await _jobs.ScheduleAsync(new SendInvoice(order.Id), TimeSpan.FromHours(1));

builder.Services.AddIronNetBackgroundJobs(builder.Configuration, jobs => jobs
    .UseEntityFramework<AppDbContext>()                                 // modelBuilder.ApplyIronNetBackgroundJobs()
    .AddHandlersFromAssembly(typeof(Program).Assembly)
    .AddRecurring<NightlyCleanup>("nightly-cleanup", "0 3 * * *",
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")));
```

Jobs are stored before `EnqueueAsync` returns, run in their own DI scope, are retried with
exponential backoff and dead-lettered after `MaxAttempts`. Several API instances can share the
EF store: each job and each recurring occurrence runs once. Handlers may still run twice after a
crash, so keep them idempotent.

### On Hangfire

```csharp
builder.Services.AddHangfire(c => c.UseSqlServerStorage(connectionString));
builder.Services.AddHangfireServer();
builder.Services.AddIronNetHangfireJobs(jobs => jobs
    .AddHandlersFromAssembly(typeof(Program).Assembly)
    .AddRecurring<CleanupJob>("cleanup", "0 3 * * *"));
```

Handlers and `IBackgroundJobQueue` stay the same; Hangfire stores the jobs, retries them and shows them on its dashboard.

## Distributed locks

`IDistributedLock` keeps two requests, two servers or two job runs from doing the same thing at
once: charging an order, decreasing stock, a nightly import. `AddIronNetRedisCache` registers the
Redis lock (shared by every instance); `AddIronNetMemoryCache` a one-process lock for development
and tests.

```csharp
[SingleInstance("orders:{OrderId}")]                 // a second call for the same order: 409
public class ChargeOrderCommand : ICommand<ChargeResult> { public Guid OrderId { get; set; } }

[SingleInstance("stock:{ProductId}", WaitSeconds = 5)] // waits up to 5 s for the first one
public class ReserveStockCommand : ICommand<bool> { ... }
```

`SingleInstanceBehavior` takes the lock after validation and releases it after the transaction
has committed, so the next request reads the committed data. `PerUser = true` limits one user,
not everyone; keys are scoped per tenant. Unlike `[Idempotent]`, a second request does not get
the first one's response: it waits or is refused.

In code (jobs, services):

```csharp
await using var handle = await locks.AcquireAsync("import:daily", TimeSpan.FromMinutes(1));
// renewed every 20 s while held; handle.Lost is cancelled if renewing fails
order.LockVersion = handle.FencingToken;              // refuse writes that carry a smaller token

var result = await locks.RunExclusiveAsync("stock:42", TimeSpan.FromSeconds(30),
    ct => ReserveAsync(ct), wait: TimeSpan.FromSeconds(5));
```

`TryAcquireAsync` returns null when the lock is taken; `AcquireAsync` throws
`LockNotAcquiredException` (409, language key `Exceptions.Lock.Busy`). Release and renewal check
the holder's token, so a holder whose lock expired cannot remove the next holder's lock. Redis keys:
`ironnet:lock:{name}` and `ironnet:lock-fence:{name}`. On a Redis that fails over, a lock can be
lost with the primary: protect writes that must never overlap with the fencing token.

## Mail templates

```text
Templates/Mail/
  en/_layout.html          <html>…<title>{{ subject }}</title>…{{{ body }}}…</html>
  en/PasswordReset.html    Subject: Reset your password, {{ Name }}
                           <p>Hello {{ Name }}, <a href="{{ Link }}">reset it</a>.</p>
  tr/PasswordReset.html
```

```csharp
builder.Services.AddIronNetMailTemplates(builder.Configuration);

await _mail.QueueAsync(new TemplatedMail
{
    To = [user.Email], Template = "PasswordReset", Language = user.Language,
    Model = new { user.Name, Link = resetUrl }
});
```

Values are HTML-encoded (`{{{ }}}` writes trusted HTML as is); templates cannot run code.
`App.X` reads `MailTemplates:Globals`. `QueueAsync` needs `AddIronNetBackgroundJobs`.

## Two-factor authentication

```csharp
// setup: show the QR code, store the secret encrypted after the first valid code
var setup = _twoFactor.BeginSetup("Shop", user.Email);
var recovery = _twoFactor.GenerateRecoveryCodes();      // show Codes once, store Hashes

// login, after the password check
if (!_twoFactor.IsDeviceRemembered(cookie, user.Id, user.SecurityStamp)
    && !await _twoFactor.VerifyCodeAsync(user.Id, secret, request.Code))
    throw new InvalidCredentialsException(...);
claims.Add(new Claim("amr", "mfa"));
claims.Add(new Claim("pv", await _permissionVersions.GetVersionAsync(user.Id)));
```

Mark sensitive requests with `[RequireTwoFactor]` or require it per role
(`IronNet:Behaviors:TwoFactor:RequiredForRoles`). After changing a user's roles call
`_permissionVersions.InvalidateUserAsync(userId)` (`InvalidateAllAsync()` after changing a role):
with `pipeline.UsePermissionVersion = true` older tokens get 401 and the client refreshes them.

## Sessions and devices

`AddIronNetJwt` records a session for every refresh token family: device, browser, OS and IP of
the login, updated on each refresh. Users can see where they are signed in and sign devices out:

```csharp
var sessions = await _sessions.ListAsync(userId);          // IsCurrent marks the caller's device
await _sessions.RevokeAsync(userId, sessionId);             // false if it is not the user's session
await _sessions.RevokeOthersAsync(userId, _currentUser.FamilyId);
await _sessions.RevokeAllAsync(userId);                     // e.g. after a password change
```

A revoked session's refresh token stops working at once. Its access token is refused by
`UserVerificationBehavior` from the next request (it checks the family's revoked marker), so a
stolen token does not live until it expires. Device names come from `IUserAgentService` when one is
registered.

## External logins and passkeys

```json
"ExternalLogins": {
  "AllowedRedirectUris": [ "https://app.example.com/auth/callback" ],
  "Providers": {
    "google":    { "Type": "Google",    "ClientId": "...", "ClientSecret": "..." },
    "microsoft": { "Type": "Microsoft", "ClientId": "...", "ClientSecret": "...", "Tenant": "common" },
    "github":    { "Type": "GitHub",    "ClientId": "...", "ClientSecret": "..." }
  }
}
```

```csharp
services.AddIronNetExternalLogins(configuration).AddIronNetExternalLoginStore<AppDbContext>();

// GET /auth/external/{provider}?redirectUri=...  -> the client navigates to Url
var challenge = await _logins.ChallengeAsync(provider, redirectUri);
// POST /auth/external/{provider} { code, state }  (from the callback page)
var identity = await _logins.CompleteAsync(provider, code, state);
string? userId = await _loginStore.FindUserAsync(identity.Provider, identity.Subject);
// none: create the user (or ask to sign in and link); only trust identity.Email when EmailVerified
```

The flow uses PKCE and a one-time state bound to the provider, and only the configured redirect
URIs. Other OpenID Connect providers: `"Type": "OpenIdConnect"` with the three endpoints.

Passkeys (`services.AddIronNetPasskeys<AppDbContext>(configuration)`, settings
`RelyingPartyId`, `RelyingPartyName`, `Origins`):

```csharp
var options = await _passkeys.BeginRegistrationAsync(userId, user.Email, user.FullName);
// browser: navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options) })
await _passkeys.CompleteRegistrationAsync(userId, credential /* credential.toJSON() */, "MacBook");

var request = await _passkeys.BeginLoginAsync();          // no user: the browser offers the site's passkeys
var result = await _passkeys.CompleteLoginAsync(assertion); // result.UserId is verified
```

Checked: one-time challenge, origin, RP id, user presence and verification, ES256/RS256 signature,
and the sign counter (a counter going back means a cloned key). Attestation is not requested, so
every authenticator (phone, security key, password manager) works. Map both tables with
`modelBuilder.ApplyIronNetAuthentication()`.

## Notifications

```csharp
services.AddIronNetNotifications(configuration, n => n
    .UseEntityFramework<AppDbContext>()      // modelBuilder.ApplyIronNetNotifications()
    .UseSignalR()                            // app.MapIronNetNotifications("/hubs/notifications")
    .AddEmail()                              // IMailService, or EmailTemplate via ITemplatedMailService
    .UseRecipients<UserRecipients>());       // INotificationRecipientResolver: e-mail, phone, push tokens, language

await _notifications.SendAsync(new NotificationMessage
{
    Type = "order.shipped",
    Title = _localization.Translate("Notifications.OrderShipped"),
    Link = $"/orders/{order.Id}",
    Data = { ["orderId"] = order.Id.ToString() },
    Channels = NotificationChannels.InApp | NotificationChannels.Email
}, [order.CustomerId]);
```

The in-app notification is stored and pushed to the user's open clients (`notification` with the
item and unread count, `unread` when the count changes elsewhere). E-mail, SMS and push go through
the background job queue when one is registered, so they are retried and do not slow the request.
`ListAsync(userId, unreadOnly, take, before)` pages newest first; `MarkReadAsync`, `MarkAllReadAsync`
and `DeleteAsync` only touch the user's own notifications. Users turn channels off per type
(`SetPreferenceAsync(userId, "marketing", NotificationChannels.Email)`, `"*"` for every type);
`Mandatory = true` messages ignore that. `PurgeAsync(TimeSpan.FromDays(90))` fits a recurring job.

The hub requires an authenticated connection. Browsers cannot send headers to WebSockets, so let
JwtBearer read the token from the query string for the hub path:

```csharp
options.Events = new JwtBearerEvents
{
    OnMessageReceived = ctx =>
    {
        if (ctx.HttpContext.Request.Path.StartsWithSegments("/hubs/notifications"))
            ctx.Token = ctx.Request.Query["access_token"];
        return Task.CompletedTask;
    }
};
```

## Impersonation

Support staff can see the application as a user, with a short-lived token and an audit trail:

```csharp
services.AddIronNetImpersonation(configuration);   // IronNet:Impersonation: MaxMinutes, ProtectedRoles, ReadOnly

[RequirePermission("Users.Impersonate")]
public sealed record ImpersonateCommand(Guid UserId, string Reason) : ICommand<ImpersonationToken>;
// handler:
var token = await _impersonation.StartAsync(new ImpersonationStart
{
    ActorId = _currentUser.UserId!, TargetUserId = user.Id.ToString(), Reason = request.Reason,
    TargetClaims = await _claims.BuildAsync(user)      // what the user's own login would get
});
await _impersonation.EndAsync(token.SessionId);         // or let it expire (no refresh token)
```

The token carries the admin in the `act` claim (`ICurrentUserService.ImpersonatorId`). Refused:
yourself, nested sessions, users with protected roles, a missing reason. `ImpersonationBehavior`
refuses ended sessions, `[DenyWhileImpersonating]` requests (password, 2FA, payments) and, with
`ReadOnly`, every command; commands that run are written to `IImpersonationAuditSink` (and the log).
Write the target's user status to the cache as at login, `UserVerificationBehavior` checks it.

## SMS and push

```csharp
services.AddIronNetNetgsm(configuration);        // or AddIronNetIletiMerkezi / AddIronNetTwilio -> ISmsSender
services.AddIronNetFcm(configuration);           // IPushSender, service account JSON or file

await _sms.SendAsync(new SmsMessage("0532 123 45 67", "Doğrulama kodunuz: 482913"));
var result = await _push.SendAsync(new PushMessage { Tokens = tokens, Title = "Kargoda", Data = { ... } });
// result.InvalidTokens: uninstalled apps, remove them

services.AddIronNetNotifications(configuration, n => n.AddSms().AddPush());   // as notification channels
```

Numbers are normalized (`PhoneNumbers.ToE164`, `ToNational`; Turkish numbers by default). A refused
message throws `MessagingException`, so queued notifications are retried. With
`PushNotificationChannel`, register an `IPushTokenCleanup` to delete dead tokens. `IronNetTestHost`
records messages in `host.Sms` and `host.Push`.

| Section (`IronNet:Services:…`) | Keys |
|---|---|
| `Sms:Netgsm` | `UserCode`, `Password`, `Header`, `IysFilter` |
| `Sms:IletiMerkezi` | `ApiKey`, `ApiSecret`, `Sender`, `Iys`, `IysList` |
| `Sms:Twilio` | `AccountSid`, `AuthToken`, `From` or `MessagingServiceSid` |
| `Push:Fcm` | `ServiceAccountJson` or `ServiceAccountFile`, `Concurrency` |

## Outgoing HTTP

`IronNet.Http` gives every `HttpClient` of the application, IronNet's own included (captcha, SMS,
push, external logins, webhooks), the standard resilience pipeline:

```csharp
builder.Services.AddIronNetHttpDefaults(builder.Configuration);

// or for one client, with its own adjustments
builder.Services.AddHttpClient<PaymentClient>().AddIronNetResilience(o => o.Retries = 1);
```

- **Retries** on network errors, 5xx, 408, 429 and attempt timeouts, with exponential backoff and jitter;
  a `Retry-After` header is honored.
- **Only safe methods are retried** (GET, HEAD, OPTIONS…). A POST whose answer was lost may already have
  happened (an SMS sent, an OAuth code used); set `RetryUnsafeMethods` for idempotent APIs.
- **Timeouts** per attempt and for the whole request, and a **circuit breaker** that fails fast
  (`BrokenCircuitException`) while a service is down.
- The incoming request's `X-Correlation-Id` is sent with outgoing calls.

```json
"IronNet": { "Services": { "Http": {
  "Retries": 3, "RetryDelaySeconds": 1, "RetryUnsafeMethods": false,
  "AttemptTimeoutSeconds": 10, "TotalTimeoutSeconds": 30,
  "BreakerFailureRatio": 0.5, "BreakerMinimumThroughput": 20, "BreakDurationSeconds": 15
} } }
```

## ETags and conditional requests

```csharp
app.UseRouting();
app.UseIronNetETags();
```

- A successful GET with a JSON body gets a weak `ETag` hashed from the body; when the client sends it back
  as `If-None-Match` and nothing changed, the answer is `304 Not Modified` without a body.
- A JSON object with a top-level `concurrencyStamp` (an `IConcurrencyAware` entity, or a DTO that carries
  its stamp) gets the strong ETag of that stamp, on GET and on the response of an update.
- Updates and deletes check the client's version with `If-Match`:

```csharp
public async Task<UpdateProductResponse> Handle(UpdateProductCommand request, CancellationToken ct)
{
    var product = await _products.GetAsync(p => p.Id == request.Id, cancellationToken: ct) ?? throw ...;
    _preconditions.Check(product); // IRequestPreconditions: 412 when If-Match names another version
    ...
}
```

`If-Match: *` and requests without the header pass; `"IronNet:Services:Preconditions": { "RequireIfMatch": true }`
answers PUT, PATCH and DELETE without it with 428. Weak tags never satisfy `If-Match`. Streamed endpoints
opt out with `[NoETag]`; responses over `IronNet:Services:ETag:MaxBodyBytes` (1 MB) are passed through
without an ETag. Language keys: `Exceptions.Precondition.Failed`, `Exceptions.Precondition.Required`.

## API versions

```csharp
builder.Services.AddIronNetApiVersioning(builder.Configuration);
...
app.UseRouting();
app.UseIronNetApiVersioning();
```

```csharp
[ApiController, ApiVersion("2.0"), Route("api/v{version:apiVersion}/products")]
public class ProductsV2Controller : ControllerBase { ... }
```

The version comes from the URL segment, the `X-Api-Version` header or `?api-version=`; a request without one
uses `DefaultVersion`. Responses list `api-supported-versions` and `api-deprecated-versions`. Retirement is
planned in configuration:

```json
"IronNet": { "Services": { "ApiVersioning": {
  "DefaultVersion": "1.0",
  "Versions": [
    { "Version": "1.0", "DeprecatedAt": "2027-01-01", "SunsetAt": "2027-07-01", "Link": "https://docs.example.com/v2" }
  ]
} } }
```

From `DeprecatedAt` responses carry `Deprecation` (RFC 9745), `Sunset` (RFC 8594) and `Link` headers and
calls are logged, so the last clients can be found; after `SunsetAt` the version answers 410 Gone
(`RejectAfterSunset`, key `Exceptions.Api.VersionRetired`). Swagger/OpenAPI documents can be grouped per
version (`'v'VVV`).

## Runtime settings

Configuration values an admin can change without a redeploy. Overrides live in the database and sit on top of
appsettings and environment variables, so `IConfiguration`, `IOptionsMonitor<T>` and `IOptionsSnapshot<T>`
see them (a singleton `IOptions<T>` keeps its startup value).

```csharp
builder.Services.AddIronNetRuntimeSettings<AppDbContext>(builder.Configuration); // after other config sources
// OnModelCreating: modelBuilder.ApplyIronNetRuntimeSettings();

await runtimeSettings.SetAsync("IronNet:Services:Http:Retries", "5");   // null removes the override
var banner = runtimeSettings.Get("Shop:Banner");
```

- Only `AllowedKeys` can change (`"Shop:*"`, exact keys); `DeniedKeys` win over them and by default cover
  connection strings, JWT settings and anything named like a secret, password, token or key.
- A value is checked against the IronNet options bound to its section before it is saved: `Retries = 500`
  or `"many"` for a number is refused (`RuntimeSettingInvalidException`, with the option errors).
- Other instances read changes every `RefreshSeconds` (30); a missing table only logs a warning.
- Each override records when and by whom it was changed (`Overrides`).

```json
"IronNet": { "Services": { "RuntimeSettings": { "AllowedKeys": [ "Shop:*", "IronNet:Services:Http:*" ] } } }
```

Language keys: `Exceptions.Settings.NotAllowed`, `Exceptions.Settings.Invalid`.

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

## Images

```csharp
builder.Services.AddIronNetImaging(builder.Configuration);

// an avatar: metadata removed, at most 1024 px, with two thumbnails
var image = await _storage.SaveImageAsync(_images, file.OpenReadStream(), $"avatar-{userId}",
    [new ImageSize(64, 64, ResizeMode.Cover), new ImageSize(256, 256)],
    maxSize: new ImageSize(1024, 1024), format: ImageFormat.Webp, subFolder: "avatars");
// image.Original.FileLocation, image.Thumbnails["64x64"].FileLocation
```

`IImageProcessor` (SkiaSharp, MIT) decodes and encodes every image again, so nothing of the original metadata
survives: EXIF, the **GPS position** of a phone photo, camera serial numbers, embedded thumbnails. The camera's
orientation is applied to the pixels first, so portraits stay upright. `Fit` keeps the whole image inside the
box, `Cover` fills it and crops the center; images are never enlarged. Transparent images saved as JPEG get a
white background. The header is checked before decoding: more than `MaxPixels` (40 MP) or `MaxInputBytes`
(25 MB) is refused (`Exceptions.Image.TooLarge`), so a small file claiming 50,000 × 50,000 pixels cannot
exhaust memory; unreadable data is `Exceptions.Image.Invalid`.

## PDF documents

```csharp
var pdf = new PdfDocument { Title = "Sipariş özeti", Footer = new PageFooter(Left: "IronNet A.Ş.") }
    .Add(new Heading("Sipariş #1042"))
    .Add(new Columns((1, new KeyValues([("Müşteri", order.Customer), ("Tarih", order.Date.ToString("d"))])),
                     (1, new QrCode($"https://shop.example/o/{order.Id}") { Align = Align.Right })))
    .Add(new Table([new TableColumn("Ürün", 3), new TableColumn("Adet", 1, Align.Right), new TableColumn("Tutar", 1, Align.Right)])
        .Row("Kalem", "3", "90,00 TL"))
    .ToPdf();                                    // byte[]; WriteTo(stream) for large documents

byte[] invoicePdf = InvoicePdf.Create(invoice, new InvoicePdfOptions { Logo = logoPng,
    BankAccounts = [new BankAccount("Ziraat Bankası", "TR..")] });
```

`IronNet.Documents` lays blocks out on pages and draws them with SkiaSharp (MIT; no AGPL or paid PDF library):
`Paragraph`, `Heading` (kept with the block after it), `Table` (rows never split; a long table continues on the
next page with its header repeated; weights or fixed widths, zebra rows, borders), `Columns`, `Stack`, `Box`,
`KeyValues`, `Image`, `QrCode` (vector modules, sharp at any zoom), `Spacer`, `Rule` and `PageBreak`. A header
block and a footer (`{page}`, `{pages}`) are printed on every page. Text wraps at word boundaries and breaks
words longer than a line. The fonts are DejaVu Sans and DejaVu Sans Bold, with every Turkish letter and `₺`. Only the
glyphs the document uses are embedded, so a one-page invoice is about 70 KB and its text can be selected and
searched. For your corporate font use `PdfFonts.FromFiles(regular, bold)` (TrueType). Linux servers need no
system packages.

`InvoicePdf` prints an `IronNet.EInvoice` `Invoice` the way GİB's viewers do: seller and buyer, scenario, type,
number, date, ETTN, the lines (discount and withholding columns appear only when used), VAT per rate,
withholdings, the payable amount in words ("YALNIZ …"), notes, bank accounts and the GİB QR code (JSON with
`vkntckn`, `ettn`, `kdvmatrah(20)`, `odenecek`…). Use it as the copy for a buyer who is not an e-Fatura user, or as a
preview. The legal document is still the signed UBL that your integrator sends. `InvoicePdf.Document(...)` returns the
`PdfDocument` before rendering, so you can add blocks of your own.

## Scheduled reports

```csharp
public sealed class SalesReport(AppDbContext db) : Report<SaleRow>   // a singleton: use IDbContextFactory for EF
{
    public override string Name => "sales";            // title: language key "Reports.sales"
    public override string? Permission => "Reports.Sales";

    public override IAsyncEnumerable<SaleRow> RowsAsync(ReportContext context, CancellationToken ct) => ...;
}

builder.Services.AddIronNetReports<AppDbContext>(builder.Configuration, typeof(Program).Assembly);
// OnModelCreating: modelBuilder.ApplyIronNetReports();   needs IronNet.BackgroundJobs, DataExchange and mail
```

`IReportService` runs a report for the current user (`RunAsync` → CSV or xlsx file) and manages their
subscriptions: `ScheduleAsync(new ScheduleRequest("sales", "0 8 * * 1", ["boss@example.com"], DataFormat.Xlsx,
"Europe/Istanbul"))`, `SchedulesAsync`, `SetEnabledAsync`, `DeleteAsync` (only their own; others' are 404).
A scheduler queues a `ReportDeliveryJob` for every due subscription (one per occurrence, also with several
instances); the job builds the file in the subscriber's language and mails it. `ReportContext.From` is the
previous delivery, so a weekly report covers the week since the last one.

Guard rails: rows (`MaxRows`) and attachment size limits, schedules more often than `MinimumIntervalMinutes`
(60) refused, at most `MaxRecipients` plain addresses, `AllowedRecipientDomains` so company data does not go to
private mailboxes, a subscription switched off after `DisableAfterFailures` failures in a row. Register an
`IReportAccess` to check before each delivery that the owner still may see the data (otherwise the permission is
checked when subscribing). Language keys: `Exceptions.Report.NotFound / InvalidSchedule / InvalidRecipient /
TooManySchedules / TooLarge`, `Reports.Mail.Subject` ({0} title, {1} date), `Reports.Mail.Body` ({0} title, {1} period).

## OpenAPI

```csharp
builder.Services.AddOpenApi(o => o.AddIronNet());
```

IronNet's rules live on the MediatR requests, not on the controllers, so a plain OpenAPI document does not know
them. `AddIronNet` finds the request each action sends (a request parameter, a request created in the action's
body, or `[HandlesRequest(typeof(...))]`) and writes into the operation what IronNet enforces:

- the Bearer security requirement (none for `[AllowAnonymousRequest]`, the API key scheme as an alternative for
  `[AllowApiKey]`) and a 401 response;
- `[RequirePermission]`, `[RequireRole]`, `[RequireTwoFactor]` → description lines and a 403 response;
- `[RateLimit]` → 429, `[Idempotent]` → 409, `[Cacheable]`, `[RequireRecaptcha]`, `[FeatureGate]` → description;
- everything as an `x-ironnet` extension for tools and generated clients.

Responses documented with XML comments or `[ProducesResponseType]` keep their own text.

## Turkish values

```csharp
public class CreateCustomerValidator : AbstractValidator<CreateCustomerCommand>
{
    public CreateCustomerValidator()
    {
        RuleFor(x => x.IdentityNumber).NotEmpty().Tckn();
        RuleFor(x => x.TaxNumber).TaxNumber();          // VKN or TCKN
        RuleFor(x => x.Iban).Iban();                    // Turkish IBANs; Iban(turkishOnly: false) for any country
        RuleFor(x => x.Phone).TurkishMobile();
        RuleFor(x => x.Plate).LicensePlate();
        RuleFor(x => x.City).Province();
    }
}

TurkishIds.IsValidTckn("10000000146");                       // check digits of the population register
Iban.Format("tr330006100519786457841326");                   // "TR33 0006 1005 1978 6457 8413 26"
Iban.TurkishBankName(iban);                                  // "Garanti BBVA", from the EFT code
Provinces.Find("sanliurfa");                                 // Province(63, "Şanlıurfa")
TurkishNumberWords.InvoiceLine(1234.50m);                    // "YALNIZ BİN İKİ YÜZ OTUZ DÖRT TÜRK LİRASI ELLİ KURUŞ"
```

The checks prove a value is well formed, not that it exists (that needs NVI, GİB or the bank). Empty values
pass, so combine them with `NotEmpty()`. Messages are language keys `Validation.TcknValidator`,
`VknValidator`, `TaxNumberValidator`, `IbanValidator`, `TurkishMobileValidator`, `LicensePlateValidator`
and `ProvinceValidator` (with `UseIronNetValidationLocalization`), in English otherwise.

### Checking a TCKN with NVİ (MERNİS)

```csharp
builder.Services.AddIronNetMernis(builder.Configuration);

var check = await _identity.VerifyAsync(new IdentityQuery(cmd.Tckn, cmd.FirstName, cmd.LastName, cmd.BirthYear));
if (check == IdentityCheck.NotMatched) throw new BusinessException("Exceptions.Identity.NotMatched");
```

`IIdentityVerifier` asks NVİ's public KPS service (`TCKimlikNoDogrula`) whether the number, every first name,
the current surname and the birth year belong together. The answer is only yes or no; nothing about the person
comes back. Names are sent in Turkish upper case (`ışık` → `IŞIK`) with the spaces tidied. A number that fails the
check digits is `InvalidNumber` and is not sent. A timeout, an error page or a SOAP fault is `Unavailable`: decide
yourself whether the user can go on (and retry later) or must wait. The number and names are never logged.
Options `IronNet:Services:Mernis`: `Endpoint`, `TimeoutSeconds` (10). The service is public but slow at
times, so call it where you must prove a real person (KYC, membership, e-Arşiv to people), not on every form.

## Money and exchange rates

```csharp
public class Product : Entity<Guid> { public Money Price { get; set; } }      // IronNet.Core.Money
builder.ComplexProperty(p => p.Price);                                        // Price_Amount, Price_Currency columns

var total = Money.Try(100) + Money.Try(20);         // 120.00 TRY; TRY + USD throws CurrencyMismatchException
var vat = total.Percent(20);                         // rounded to the currency's minor unit
var parts = Money.Try(100).Split(3);                 // 33.34, 33.33, 33.33: the parts always add up

builder.Services.AddIronNetTcmbExchangeRates(builder.Configuration);
var usd = await _rates.ConvertAsync(Money.Try(1000), "USD");                   // IExchangeRates, latest bulletin
var rate = await _rates.GetRateAsync("EUR", "TRY", invoiceDate.AddDays(-1));   // VUK: the previous day's bulletin
```

TCMB publishes on working days at 15:30; a date without a bulletin (weekend, holiday) uses the last one
before it. Past bulletins are cached for good, `today.xml` for `LatestCacheMinutes`. Rates are TRY per unit
(JPY is quoted per 100 and divided), cross rates go through TRY, and the rate type is `ForexBuying` (döviz
alış) unless `IronNet:Services:Tcmb:RateType` says otherwise. A missing rate is `ExchangeRateUnavailableException`
(503). Another source implements `IExchangeRateProvider`.

## Payments (iyzico, PayTR, Stripe)

```csharp
builder.Services.AddIronNetPayments(builder.Configuration).AddIyzico().AddPayTR().AddStripe();

// checkout: send the buyer to session.PaymentPageUrl (or show EmbedHtml / an iframe)
var session = await _payments.Default.CreateCheckoutAsync(new CheckoutRequest
{
    OrderId = order.Number,                      // letters and digits
    Amount = order.Total,                        // Money
    Buyer = new PaymentBuyer { Id = …, FirstName = …, LastName = …, Email = …, Address = …, City = …, Ip = _ip.GetClientIp() },
    Items = order.Lines.Select(l => new PaymentItem { Id = …, Name = …, Price = l.UnitPrice, Quantity = l.Quantity }).ToList(),
    ReturnUrl = "https://api.example.com/payments/iyzico/return",
    MaxInstallments = 6
});

// callback / webhook endpoint ([AllowAnonymous]): verify, compare with the stored order, fulfil once
app.MapPost("/payments/{gateway}/callback", async (string gateway, HttpRequest request, IPaymentGateways payments, ...) =>
{
    var result = await payments.Get(gateway).CompleteAsync(await PaymentCallback.ReadAsync(request));
    var order = await orders.FindAsync(result.OrderId);
    if (result.Succeeded) { result.EnsureFor(order.Number, order.Total); await orders.MarkPaidAsync(order, result.PaymentId); }
    return result.Acknowledgement is { } ok ? Results.Text(ok) : Results.Redirect(...);
});

await gateway.RefundAsync(new RefundRequest { PaymentId = order.PaymentId, OrderId = order.Number, Amount = Money.Try(50) });
```

The card is entered on the provider's page, so card data never reaches the application. Callbacks are
verified before anything is believed: iyzico's token is looked up server to server (IYZWSv2-signed),
PayTR's notification hash and Stripe's `Stripe-Signature` (with a 5-minute replay window) are checked in
constant time; a forged one is `PaymentCallbackException` (400). `EnsureFor` compares the verified order
number and amount with the order stored on the server (409 `PaymentMismatchException`). Callbacks repeat,
so mark orders paid idempotently. PayTR's notification URL is set in its panel and must answer `OK`
(`Acknowledgement`). Provider errors are `PaymentGatewayException` (502). Language keys:
`Exceptions.Payment.GatewayError`, `Exceptions.Payment.InvalidCallback`.

| Section (`IronNet:Services:Payments:…`) | Keys |
|---|---|
| (root) | `Default` (gateway name when several are registered) |
| `Iyzico` | `ApiKey`, `SecretKey`, `BaseUrl` (sandbox by default; `https://api.iyzipay.com` in production) |
| `PayTR` | `MerchantId`, `MerchantKey`, `MerchantSalt`, `TestMode`, `Debug`, `TimeoutMinutes` (30) |
| `Stripe` | `SecretKey`, `WebhookSecret`, `WebhookToleranceSeconds` (300) |

## Cargo (Yurtiçi, Aras, MNG, Sürat)

```csharp
builder.Services.AddIronNetShipping(builder.Configuration)
    .AddYurtici().AddMng();                                   // .AddAras(), .AddSurat(), .AddInMemory() in tests

var cargo = _carriers.Get("yurtici");                          // ICargoProviders; or inject ICargoProvider if only one
var result = await cargo.CreateAsync(new ShipmentRequest
{
    ReferenceKey = order.Code,                                 // your key: unique per shipment, used to track and cancel
    Receiver = new ShipmentReceiver { Name = "Ayşe Yılmaz", Address = "…", City = "İzmir", District = "Konak", Phone = "0532 111 22 33" },
    Pieces = 2, Desi = 3, Kg = 2.5m,
    CashOnDelivery = 150                                       // kapıda ödeme; CashOnDeliveryByCard for card
});
if (!result.Succeeded) throw new SafeException(result.Message!);     // ErrorCode is the carrier's own code

var info = await cargo.TrackAsync(order.Code);                 // null: the carrier does not know the key
// info.Status: Created, Accepted, InTransit, AtDeliveryBranch, OutForDelivery, Delivered, NotDelivered, Returning, Returned, Cancelled…
// info.TrackingNumber exists once the branch takes the parcel in; info.TrackingUrl is the carrier's public page
await cargo.CancelAsync(order.Code);                           // false when the parcel is already on its way
```

```json
"IronNet": { "Services": { "Shipping": {
  "Yurtici": { "Username": "", "Password": "", "UseTest": true },
  "Aras":    { "Username": "", "Password": "", "QueryUsername": "", "QueryPassword": "", "CustomerCode": "", "UseTest": true },
  "Mng":     { "ClientId": "", "ClientSecret": "", "CustomerNumber": "", "Password": "", "UseTest": true },
  "Surat":   { "CustomerCode": "", "Password": "", "WebPassword": "" }
} } }
```

Each carrier's own codes and texts become `ShipmentStatus`, and its movements become `TrackingEvent`s (time,
text, branch). Phone numbers are normalized to the format each carrier wants. Faults and unreachable services
throw `CargoProviderException`; a refused shipment is a result with `Succeeded = false`. MNG's token is cached
and renewed on 401. Track with a background job (shipments change a few times a day) rather than on every page view.

The requests follow each carrier's integration documents and published sample code; they were not tested
against the live services. Try each with your account on its test environment before going live (Yurtiçi's
published test user is `YKTEST` / `YK`, Aras's `neodyum` / `nd2580`). For Sürat the SOAP namespace is the
common `http://tempuri.org/`; if your account's WSDL says otherwise, set `Url` and report it.

## E-invoices (e-Fatura, e-Arşiv)

```csharp
builder.Services.AddIronNetEInvoice();                                  // + your integrator as IEInvoiceProvider
builder.Services.AddScoped<IEInvoiceProvider, MyIntegratorClient>();     // AddIronNetEInvoice(inMemory: true) in development

var profile = await _einvoices.ProfileForAsync(buyer);                   // e-Fatura user? TEMELFATURA : EARSIVFATURA
var invoice = new Invoice
{
    Number = await _numbers.NextAsync("IRN", 2026),                      // IInvoiceNumberSequence: no gaps within a year
    IssueDate = today, Profile = profile, Seller = company, Buyer = buyer,
    Lines =
    [
        new InvoiceLine { Name = "Yazılım lisansı", Quantity = 2, UnitPrice = 500, DiscountPercent = 10, VatRate = 20 },
        new InvoiceLine { Name = "Temizlik", Quantity = 8, UnitCode = "HUR", UnitPrice = 250, VatRate = 20,
                          Withholding = new Withholding("616", 50) },      // with Type = InvoiceType.Withholding
    ],
    Notes = [TurkishNumberWords.InvoiceLine(total)]                      // IronNet.Turkiye
};
var submission = await _einvoices.SendAsync(invoice);                    // keep invoice.Uuid (ETTN) and the status
```

`InvoiceTotals.Of` calculates each line (quantity × price − discount, VAT and withholding rounded per line)
and sums them, so totals equal the printed lines. `UblWriter.ToXml / ToBytes` writes UBL-TR 1.2 in the UBL
schema's element order: SATIS, IADE (with `ReturnOf`), TEVKIFAT, ISTISNA (0 % with the exemption code),
OZELMATRAH, IHRACKAYITLI; foreign currencies with `PricingExchangeRate` (the TCMB rate of the previous day);
e-Arşiv with its send type. `InvoiceChecks.Validate` reports what GİB would refuse (number format and year,
VKN/TCKN, person or company names, VAT rates, missing exemption codes, withholding without TEVKIFAT, returns
without a reference) and `SendAsync` refuses e-Arşiv to a registered e-Fatura user and e-Fatura to anyone
else (`InvalidInvoiceException`, 400, with `Errors`).

Signing with the financial seal and delivery go through a special integrator (özel entegratör).
`IronNet.EInvoice.Integrators` has four; for another, implement `IEInvoiceProvider` (`FindRecipientAsync`,
`SendAsync`, `GetStatusAsync`). `InMemoryEInvoiceProvider` stands in for development and tests.

### e-İrsaliye and e-SMM

```csharp
builder.Services.AddIronNetEDespatch();      // + your integrator as IEDespatchProvider (inMemory: true for tests)
builder.Services.AddIronNetESmm();           // + IESmmProvider

await _despatches.SendAsync(new DespatchAdvice
{
    Number = "IRS2026000000001", IssueDate = today, DespatchDate = today, DespatchTime = new(9, 30),
    Supplier = company, Customer = buyer,                       // DeliveryAddress when the goods go elsewhere
    Plate = "34ABC123", Drivers = [new Driver("Mehmet", "Kaya", "10000000146")],   // or Carrier = cargo company
    Lines = [new DespatchLine { Name = "Sunucu kabini", Quantity = 2, UnitPrice = 12500 }]
});

var receipt = new FreelanceReceipt                             // serbest meslek makbuzu
{
    Number = "SMM2026000000001", IssueDate = today, Issuer = me, Client = client,
    Lines = [new FreelanceReceiptLine { Name = "Danışmanlık", Gross = 10_000 }],   // VAT 20 % by default
    VatWithholdingPercent = 50                                  // KDV tevkifatı 5/10, when it applies
};
FreelanceReceiptTotals.Of(receipt);     // Gross 10 000, stopaj 2 000 (20 % from companies, 0 from people), VAT 2 000, net 9 000
await _smm.SendAsync(receipt);
```

`DespatchWriter` writes UBL-TR DespatchAdvice (TEMELIRSALIYE, SEVK) and `DespatchChecks` applies GİB's rules:
a delivery address with district, city and a valid postal code, a driver with plate or a carrier, drivers' TCKN,
the despatch date and time. `IEDespatchService.SendAsync` refuses customers who are not e-İrsaliye users
(they get a printed waybill). `FreelanceReceiptWriter` writes the e-SMM as a UBL Invoice with ProfileID
EARSIVBELGE and type SERBESTMESLEKMAKBUZU: income tax withholding (GV stopajı, 0003) in the tax total, VAT
withholding (9015) in the withholding total, gross calculation. Both documents pass the UBL 2.1 schema; the
integrator signs them. The integrators above send e-Fatura and e-Arşiv only: implement `IEDespatchProvider` /
`IESmmProvider` for your integrator's e-İrsaliye and e-SMM services.

### Integrators (İzibiz, Uyumsoft, eLogo, Sovos)

```csharp
builder.Services.AddIzibizEInvoice(builder.Configuration);     // or AddUyumsoftEInvoice, AddElogoEInvoice, AddSovosEInvoice
```

```json
"IronNet": { "Services": { "EInvoice": {
  "Izibiz":   { "Username": "", "Password": "", "SenderAlias": "urn:mail:defaultgb@…", "UseTest": true },
  "Uyumsoft": { "Username": "", "Password": "", "UseTest": true },
  "Elogo":    { "Username": "", "Password": "", "UseTest": true },
  "Sovos":    { "Username": "", "Password": "", "TaxNumber": "", "SenderAlias": "urn:mail:defaultgb@…", "UseTest": true }
} } }
```

| Integrator | Authentication | e-Fatura | e-Arşiv |
|---|---|---|---|
| İzibiz | `LoginRequest` session (renewed on 10002/10004) | `SendInvoiceRequest` with sender/receiver boxes | `WriteToArchiveExtended` (NORMAL or INTERNET, optional mail) |
| Uyumsoft | WS-Security UsernameToken | `SendInvoice`, UBL inline, scenario eInvoice | the same call, scenario eArchive |
| eLogo | `Login` session (renewed on -2) | `SendDocument` DOCUMENTTYPE=EINVOICE, zipped UBL + MD5 | DOCUMENTTYPE=EARCHIVE |
| Sovos (Foriba) | HTTP Basic | `sendUBL`, zipped UBL | `sendInvoice` on the e-Arşiv service |

The integrator signs and envelopes the document; `SendAsync` answers `Queued`, and `GetStatusAsync` follows
it to `Sent`, `Delivered`, `Accepted` / `Rejected` (TICARIFATURA) or `Failed` (GİB's codes 1000…1300 are mapped
the same way everywhere). A document the integrator refuses (schematron, duplicate number) comes back as
`Failed` with its code and message; an outage or wrong password throws `IntegratorException`.
Poll the status from a background job until it settles.

The requests follow each integrator's WSDL and documents and published sample clients; they were not run
against the live services. Try yours on its test environment first (İzibiz test VKN `4840847211`, eLogo
`pb-demo.elogo.com.tr`, Sovos `*test.fitbulut.com`). Uyumsoft's e-Arşiv status uses the same outbox query
as e-Fatura, and Sovos's e-Arşiv status only tells queued, reported or cancelled.

## Plans, subscriptions and quotas

```csharp
builder.Services.AddIronNetBilling<AppDbContext>(builder.Configuration);    // OnModelCreating: modelBuilder.ApplyIronNetBilling();
builder.Services.AddScoped<IUsageCounter, UserCounter>();                    // "Users" = live count of the tenant's users
builder.Services.AddIronNetPayments(builder.Configuration).AddStripe().AddIyzico().AddSubscriptions();

[RequiresPlanFeature("Exports")]                  // 402 without it
public sealed record ExportOrdersQuery : IRequest<FileResult>;

[ConsumesQuota("Invoices")]                       // 402 past the limit; rolled back with a failed command
public sealed record CreateInvoiceCommand(...) : ICommand<Guid>;
```

```json
"Billing": {
  "DefaultPlan": "free", "GraceDays": 3,
  "Plans": {
    "free": { "Limits": { "Invoices": 20, "Users": 2 } },
    "pro":  { "Price": 499, "Currency": "TRY", "Interval": "Month", "TrialDays": 14, "Features": [ "Exports" ],
              "Limits": { "Invoices": -1, "Users": 25 }, "StripePriceId": "price_…", "IyzicoPlanCode": "…" }
  }
}
```

Plans live in configuration (`IronNet:Services:Billing`). A plan's name is the language key `Plans.{code}`
(or `NameKey`). A subscription belongs to the tenant, or to the user when there is no multi-tenancy (`ISubscriptionOwner`).
Owners without one are on `DefaultPlan`. In `Limits`, `-1` is unlimited and a metric that is not listed is not included. Limits count
per month from the subscription's start, also on yearly plans; free owners' counts reset every calendar month. A
metric with an `IUsageCounter` (users, projects) is a live count, not a use per month: `[ConsumesQuota("Users")]`
checks `count + 1 ≤ limit`. A use is one atomic `UPDATE … WHERE Used + n <= limit`, so parallel requests on several instances
cannot both take the last unit. `IQuotas` also gives `UsageAsync` / `UsagesAsync` (for a "3 of 20 invoices"
bar), `TryConsumeAsync` and `ReleaseAsync` (a deleted invoice gives its unit back).

`ISubscriptions` manages the lifecycle:
- `StartAsync(owner, plan)` starts a trial (once per owner) or, with `paid: true` after the first payment, an active period.
- `RenewAsync` adds a paid period that follows the current one, and applies a pending downgrade.
- `ChangePlanAsync(plan, atPeriodEnd)` changes the plan now (upgrade) or at the period end (downgrade).
- `CancelAsync` cancels at the period end, or at once with `immediately`.
- `MarkPastDueAsync` marks a renewal that failed.

An unpaid period stays `PastDue` for `GraceDays`, then the owner falls back to the default plan. A cancelled
subscription keeps its plan until the paid period ends. Reads apply this at once. A background service writes the new
status to the rows and tells `ISubscriptionObserver`s, so you can send "your trial has ended" mails. Exceptions:
`PlanFeatureRequiredException` and `QuotaExceededException` (402, keys `Exceptions.Plan.FeatureRequired` {0} feature
and `Exceptions.Quota.Exceeded` {0} metric, {1} limit). OpenAPI marks such endpoints with 402.

Recurring payments: `SubscriptionPayments.CheckoutAsync("stripe" | "iyzico", plan, buyer, returnUrl)` opens the
gateway's subscription checkout. The gateway keeps the card and charges every period. Your webhook endpoint
(a command) calls `HandleAsync(gateway, await PaymentCallback.ReadAsync(Request))`, which verifies the call and
starts, renews, marks past due or cancels the subscription. Events may arrive in any order or twice.
`CancelAsync` and `ChangePlanAsync` act at the gateway and here.

- **Stripe** (Billing, `StripePriceId`): Checkout in subscription mode; the events are `checkout.session.completed`,
  `invoice.paid`, `invoice.payment_failed` and `customer.subscription.deleted`, signed with the webhook secret. Upgrades are
  prorated.
- **iyzico** (`IyzicoPlanCode`, a pricing plan created in the iyzico panel or API): the subscription checkout form
  posts a token to the return URL. Its webhooks (`subscription.order.success` / `failure`) are not trusted as
  sent: the subscription and its last order are read back from the API with your keys. This is because iyzico's
  signature for subscription events is only enabled per account on request.
- **PayTR** has no subscriptions: charge each period with a one-time checkout and call `RenewAsync` when it is paid.

The iyzico subscription client follows iyzico's official SDKs. Run it once against the sandbox before going
live (`BaseUrl` `https://sandbox-api.iyzipay.com`).

## Webhooks

```csharp
builder.Services.AddIronNetWebhooks(builder.Configuration);

await _webhooks.QueueAsync(endpoint.Url, endpoint.Secret, "order.paid", new { order.Id, order.Total });

// receiving
app.MapPost("/hooks/payments", Handle).RequireWebhookSignature("Webhooks:Payments:Secret");
[VerifyWebhookSignature("Webhooks:Payments:Secret")] public IActionResult Receive(...) { ... }
```

Receivers check `X-Webhook-Signature` = `t={unix},v1=hex(HMAC-SHA256(secret, "{t}.{body}"))` and
should ignore a repeated `X-Webhook-Id`. Deliveries only go to public https addresses.

## Upload checks

Uploads are refused when their first bytes do not match the extension or look like an executable.
Add `builder.Services.AddIronNetClamAv(builder.Configuration)` to scan every upload with clamd.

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

## Telemetry

```csharp
builder.Services.AddIronNetTelemetry(builder.Configuration);   // IronNet:Telemetry:OtlpEndpoint = http://collector:4317
```

Traces: HTTP requests, outgoing HTTP calls, every MediatR request, background jobs, webhook deliveries.
Metrics: `ironnet.request.duration`, `ironnet.outbox.messages`, `ironnet.jobs.runs` / `.duration`,
`ironnet.webhooks.deliveries`, `ironnet.security.refusals`, `ironnet.features.evaluations`, plus ASP.NET
Core, HttpClient and runtime metrics. Without an endpoint nothing is exported.

## Feature flags

```csharp
builder.Services.AddIronNetFeatureFlags(builder.Configuration);

[FeatureGate("NewCheckout")] public class PlaceOrderCommand : IRequest<OrderDto> { ... }

if (await _features.IsEnabledAsync("Reports")) { ... }
await _flagManager.SetAsync(new FeatureFlag { Name = "NewCheckout", Enabled = true, Percentage = 10, Roles = ["BETA"] });
```

```json
"FeatureFlags": { "Flags": { "NewCheckout": { "Enabled": true, "Percentage": 20, "Users": ["42"], "Tenants": ["acme"] } } }
```

## Cloud storage

```csharp
builder.Services.AddIronNetS3Storage(builder.Configuration);          // or AddIronNetAzureBlobStorage
var file = await _storage.SaveAsync(stream, "photo.png", id.ToString(), "avatars");
string? link = await _storage.GetUrlAsync(file.FileLocation, TimeSpan.FromMinutes(10), "photo.png");

// large files straight from the browser
var target = await _storage.CreateUploadAsync("video.mp4", id.ToString(), "videos", TimeSpan.FromMinutes(15));
// ...client PUTs the file to target.Url with target.Headers, then:
var checkedFile = await _storage.ConfirmUploadAsync(target.FileLocation, "video.mp4");
```

Upload rules stay in `IronNet:Services:Storage`; the bucket/account in `S3` or `AzureBlob`.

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

## Validation messages

```csharp
app.Services.UseIronNetValidationLocalization();
```

```json
"Validation": {
  "NotEmptyValidator": "{PropertyName} alanı zorunludur.",
  "Properties": { "Email": "E-posta", "CreateUserCommand": { "Name": "Ad soyad" } },
  "Order": { "TooSmall": "{PropertyName} en az {ComparisonValue} olmalı." }
}
```

FluentValidation's messages and property names follow the request's language; keys the files lack fall
back to FluentValidation's own translations. `.WithMessage("Validation.Order.TooSmall")` is translated
with the rule's placeholders.

## Analyzers

IronNet.Core brings compile-time checks for mistakes that otherwise only show at run time:

| Id | Finds |
|---|---|
| IRN001 | `{Name}` in a `[Cacheable]` / `[CacheRemove]` key that is not a public property of the request |
| IRN002 | `[CacheRemove]` key that no `[Cacheable]` key in the project produces (info) |
| IRN003 | `[Idempotent]` without `IIdempotentRequest` |
| IRN004 | `[RequireRecaptcha]` without `IRecaptchaRequest` (error) |
| IRN005 | `[AllowAnonymousRequest]` next to `[RequireRole]` / `[RequirePermission]` / `[RequireTwoFactor]` |
| IRN006 | a pipeline behavior that MediatR skips for `bool`/`int`/`Guid` or void requests because of its constraints |

Silence one where it is intended: `#pragma warning disable IRN002` or `dotnet_diagnostic.IRN002.severity = none` in `.editorconfig`.

## AI (Claude, OpenAI, Ollama)

`IronNet.AI` builds on Microsoft.Extensions.AI: the configured model is an `IChatClient` (Claude through the official
Anthropic SDK, OpenAI or any OpenAI-compatible server, Ollama), so everything written for `IChatClient` (tools,
structured output, middleware) works with it.

```json
"IronNet": { "Services": { "AI": {
  "Provider": "Anthropic",
  "Model": "claude-opus-5-5",
  "LightModel": "claude-haiku-5-5",
  "Embeddings": { "Provider": "Ollama", "Model": "bge-m3", "Endpoint": "http://localhost:11434" }
} } }
```

```csharp
builder.Services.AddIronNetAI(builder.Configuration)
    .AddEfVectorStore<AppDbContext>();          // optional: embeddings in the database
// OnModelCreating, with AddEfVectorStore: modelBuilder.ApplyIronNetVectors();
```

- **Keys:** `ApiKey` belongs in a secret vault or an environment variable, never in `appsettings.json`. With Anthropic
  and no `ApiKey`, the SDK reads `ANTHROPIC_API_KEY`. OpenAI needs a key unless `Endpoint` points to a local server.
- **Options:** `Provider` (`Anthropic`, `OpenAI`, `Ollama`), `Model` (Anthropic default `claude-opus-5-5`; required for
  the others), `LightModel` (summaries, classification, translation), `Endpoint` (OpenAI-compatible base URL, Ollama
  URL, or a proxy for Anthropic), `MaxOutputTokens` (16000), `Embeddings` (`Provider` OpenAI or Ollama, `Model`,
  `ApiKey`, `Endpoint`; Anthropic has no embeddings), `ChunkCharacters` (1500), `ChunkOverlap` (200).
- **Registered:** `IChatClient` with tool calls, logging and OpenTelemetry (`IronNet.AI` source), the light model as a
  keyed `IChatClient` (`AiKeys.Light`), `IAiAssistant`, and with embeddings `IEmbeddingGenerator<string, Embedding<float>>`
  and `ISemanticIndex`. An `IChatClient` you register before `AddIronNetAI` wins.

`IAiAssistant` covers the everyday calls:

```csharp
public sealed class ReadInvoiceMailHandler(IAiAssistant ai) : IRequestHandler<ReadInvoiceMailCommand, InvoiceDraft>
{
    public async Task<InvoiceDraft> Handle(ReadInvoiceMailCommand request, CancellationToken cancellationToken)
    {
        // The record's JSON schema is the response format; validate the result like user input.
        var draft = await ai.ExtractAsync<InvoiceDraft>(request.MailBody, cancellationToken: cancellationToken);
        string kind = await ai.ClassifyAsync(request.MailBody, ["Invoice", "Refund", "Other"], cancellationToken: cancellationToken);
        return draft with { Kind = kind };
    }
}
```

`AskAsync(prompt, instructions)`, `ExtractAsync<T>`, `SummarizeAsync(text, maxWords, language)`,
`ClassifyAsync(text, labels)` (returns one of the labels exactly, otherwise `AiResponseException`, 502) and
`TranslateAsync(text, language)` (keeps `{0}` placeholders and markup). The last three use `LightModel` when it is set.

**Semantic search** finds records by meaning ("kaç günde iade" finds "cayma hakkı 14 gün"):

```csharp
await index.IndexAsync("products", product.Id.ToString(), $"{product.Name}\n{product.Description}", new { product.CategoryId });
var hits = await index.SearchAsync("products", "su geçirmez yürüyüş ayakkabısı", top: 10);   // Id, Score, Text, Metadata
var answer = await index.AnswerAsync("faq", "Ürünü kaç gün içinde iade edebilirim?");       // Text with [id] citations, Sources
```

Text is cut into overlapping chunks (`TextChunker.Split`), embedded and stored; `IndexAsync` replaces a record's
earlier chunks and `RemoveAsync` drops them. Index when the record changes: in the same command (the command's
transaction saves the `EfVectorStore` rows with the record), or in a background job for bulk re-indexing, which then
calls `IUnitOfWork.SaveChangesAsync` itself because no command transaction runs there.
Search returns one hit per record above `minScore` (cosine, default 0.3). `AnswerAsync` answers only from the best
chunks, cites them as `[id]` and says so when they do not hold the answer. The index does not know permissions:
filter hits by what the user may see, and use one collection per tenant (`$"products:{tenantId}"`) in multi-tenant apps.

Stores: `InMemoryVectorStore` (default; tests and small data rebuilt at start) and `EfVectorStore<TContext>`
(`VectorEntries`, vectors as float32 bytes, scored in process: fine up to tens of thousands of chunks per collection;
its changes are saved by your SaveChanges). For larger data implement `IVectorStore` over pgvector, SQL Server's vector
type, Qdrant or Azure AI Search.

Costs: every call is billed by the provider. Put `[ConsumesQuota("AiRequests")]` on commands that call the model to cap
use per plan, and `[RateLimit]` on public ones. Tests: register a fake `IChatClient` / `IEmbeddingGenerator` before
`AddIronNetAI`, or use `new AiAssistant(fakeChat)` directly.

## Testing

```csharp
await using var host = IronNetTestHost.Create(b => b
    .AddAssemblyOf<CreateProductCommand>()      // handlers, validators, job handlers
    .UseSqlite<AppDbContext>());               // real SQL, schema created, gone after the test

host.User.SignIn(TestUser.NewId(), permissions: ["Products.Create"]);
int id = await host.SendAsync(new CreateProductCommand { Name = "Pen" });   // authorization, validation, transaction…

Assert.Single(host.Mail.Sent);
host.Clock.Advance(TimeSpan.FromMinutes(5));
await host.RunDueJobsAsync();
```

`host.Client.IpAddress` for rate limits, `host.SetUserStatus(id, active: false)` for banned accounts,
`host.Localization.Add(key, text, "tr")`, `host.Recaptcha.Result`, `host.Storage`, `host.Tenant.Set("acme")`.
Anything registered through `b.Services` replaces the matching test double.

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

## Development

```bash
dotnet build IronNet.sln
dotnet test IronNet.Tests
```

Package versions are managed centrally in `Directory.Packages.props`; shared project settings
are in `Directory.Build.props`.

### Claude skill

`plugins/ironnet` is a Claude Code plugin that teaches Claude this framework: conventions, pitfalls,
a complete feature and the references below. Install it in Claude Code:

```text
/plugin marketplace add murataltinisik/ironnet
/plugin install ironnet@ironnet
```

For a single project, copy `plugins/ironnet/skills/ironnet` to the project's `.claude/skills/`.
For claude.ai, zip that folder and upload it under Settings → Capabilities → Skills.

Commands: `/ironnet:check` runs `skills/ironnet/scripts/ironnet-check.cs` (a .NET 10 file-based app,
`dotnet run ironnet-check.cs -- <solution>`) and reports what compiles but fails at run time:
unseeded permissions, `Translate` keys missing from a language file, per-user lists cached without
`PerUser`, secret `QueryFields`, database lists without filter or sort (or whose handler drops them), SaveChanges in handlers, writes in queries, commands without a
validator or cache removal, queries that require a write permission, undocumented actions, entities
missing from the model snapshot and, in an IronNet Client next to the solution (or `--client <dir>`),
missing texts, unseeded permissions and calls to missing controllers. The plugin's Stop hook runs it
when Claude finishes a turn that changed an IronNet solution and hands errors in the changed files
back to Claude (`IRONNET_CHECK_HOOK=0` turns it off). The other commands:

| Command | What it does |
|---|---|
| `/ironnet:system <idea>` | A whole system from an idea ("an e-commerce site"): questions about the goal and what makes it different, a plan with phases for approval, then each phase built and checked; `continue` resumes from `.ironnet/plan.md` |
| `/ironnet:new-project <Name>` | A new Web API (and Client) from the templates, with `.env` and generated secrets |
| `/ironnet:feature <Entity> [fields]` | A complete feature: entity to controller, permissions, language keys, migration |
| `/ironnet:endpoint <Feature> <Operation>` | One command or query added to an existing feature |
| `/ironnet:permission <Plural.Action> [roles]` | A permission with a fixed-id seed row, role grants, the attribute and the Client check |
| `/ironnet:test <Feature>` | Tests through the real pipeline with `IronNetTestHost` |
| `/ironnet:migration <Name> [apply]` | An EF Core migration with data-losing operations flagged before it is applied |
| `/ironnet:add-payments`, `add-billing`, `add-ai`, `add-cargo`, `add-einvoice`, `add-comments` | A package set up: registration, settings and secrets in `.env`, a working example in the project |
| `/ironnet:from-database <connection>` | Entities and features from the tables of an existing database, with a baseline migration |
| `/ironnet:from-spec <file>` | Features from a Markdown, Excel or OpenAPI spec, after a plan is agreed |
| `/ironnet:relation <A> <B> <1-1\|1-n\|n-n>` | A relation: foreign key, configuration, join entity, rules, DTOs and the Client select |
| `/ironnet:enum <Name> <values>` | An enum with translated names, validators, a lookup and the Client select |
| `/ironnet:role <Name> <permissions>` | A role with fixed-id seed rows for the role and its grants |
| `/ironnet:seed-data <Entity> [count]` | Realistic fake development data (Turkish names, valid TCKN, IBAN, phone), development only |
| `/ironnet:add-login`, `add-storage`, `add-notifications`, `add-report` | External logins, passkeys and 2FA; file storage; notifications with SMS and push; scheduled reports |
| `/ironnet:saga`, `setting`, `feature-flag`, `add-language` | A saga with compensation; a runtime setting; a feature flag; a new language in the API and Client |
| `/ironnet:add-field <Entity> <Name:type>` | A field added in every layer: configuration, requests, validators, mapping, filters, Client, migration |
| `/ironnet:rename <Old> <New>` | A feature or field renamed everywhere, with `RenameTable` / `RenameColumn` so the data stays |
| `/ironnet:remove-feature <Feature>` | A feature removed with its registrations, seed rows, texts and screen, after a dependency check |
| `/ironnet:translate [languages]` | Missing language keys filled with real texts in every language |
| `/ironnet:job`, `workflow`, `import-export`, `search`, `mail-template`, `webhook`, `multi-tenant` | A framework feature set up in the project the way this guide describes it |
| `/ironnet:client-screen <Feature>` | A Client screen: list, form, RTK Query endpoints, route, menu, texts, permissions |
| `/ironnet:client-sync [repo URL \| folder \| OpenAPI URL]` | The API controllers the Client does not call yet, also from an API in another repository (GitHub URL, folder or OpenAPI address); changes since the last sync; screens on request |
| `/ironnet:why403 <route>` | Why an endpoint answers 401/403/402/409/429/500 |
| `/ironnet:review [base]` | Pending changes reviewed before a commit, with a pull request summary |
| `/ironnet:deploy-check` | The production checklist against the solution |
| `/ironnet:upgrade [version]` | Package versions, upgrade steps and new language keys |
| `/ironnet:security-audit`, `kvkk-audit`, `perf` | Report-only audits: security holes, personal data (KVKK / GDPR), slow queries and missing indexes |
| `/ironnet:api-diff [base]` | Breaking API changes against a branch, with versioning suggestions |
| `/ironnet:explain-error <error>` | An error or stack trace explained and traced to the code |
| `/ironnet:explain [feature]` | How a request or feature works end to end |
| `/ironnet:http-file [feature]` | A `.http` file (or Postman collection) with authenticated requests |
| `/ironnet:docker`, `/ironnet:ci` | Dockerfile and docker-compose; a GitHub Actions workflow with tests, checker and migration check |
| `/ironnet:cleanup`, `test-gaps`, `load-test` | Unused permissions, keys and screens; untested rules and commands; a k6 load test |
| `/ironnet:er-diagram`, `docs`, `release-notes` | A Mermaid ER diagram; architecture and onboarding docs; release notes since a tag |
| `/ironnet:sync-skill` | For maintainers: the template and Client guides from the latest commits of IronNet.TestAPI and IronNet.Client |

`SKILL.md`, `references/new-project.md`, `template.md`, `client.md`, `conventions.md`, `pitfalls.md`,
`troubleshooting.md`, `testing-guide.md`, `deployment.md`, `studio.md`, `database-redis.md` and
`examples/` are written by hand; update `template.md`, `client.md` and `new-project.md` when the
templates or Studio's new-project wizard changes (`/ironnet:sync-skill`). `template-features.md` and
`client-pages.md` come from `python3 scripts/sync-templates.py <TestAPI> <Client>`. `references/api/`
is generated from the public interfaces and registration methods in `src/`. The other references are
cut from this guide and `upgrade.md` from
the changelog's upgrade notes, `**Upgrade:**` sentences and language keys, so after changing them, or
the version, run `python3 scripts/build-skill.py`. `--check` fails while they are out of date, and the
script fails when a new guide section is not assigned to a reference file.

`plugins/ironnet/evals/` holds the skill's eval suite (per-user lists, commands, uploads, 403s,
payments, a Turkish feature request, stale caches, Client screens, Studio's Generator, Redis keys,
message placeholders, plan quotas, entity comments, AI extraction and semantic search, cargo, locks). `claude plugin eval plugins/ironnet` runs every case with and without the plugin and
reports the difference; it calls the model, so it is not part of CI.

## License

IronNet is released under the [MIT License](LICENSE).
