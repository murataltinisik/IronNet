<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Request pipeline, attributes, validation and analyzers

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
