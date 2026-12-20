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
   `[RequirePermission]`, `[AllowApiKey]`), **UserVerification**, your post-authentication behaviors.
6. **XssSanitization** and **SqlInjectionGuard** – see below.
7. **PaginationGuard** – `Page`/`Size` ≥ 1, `Size` ≤ `MaxPageSize`.
8. **Validation** – FluentValidation.
9. **Idempotency** (`[Idempotent]` + `IIdempotentRequest`) and **Caching** (`[Cacheable("Orders:{Page}", PerUser = true)]`).
10. **AuditLog** (opt-in, `[AuditLog]` + your `IAuditLogWriter`) and **CacheRemove** (`[CacheRemove]`).
11. **Transaction** – every `ICommand<T>` runs in one transaction and is saved after the handler.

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
