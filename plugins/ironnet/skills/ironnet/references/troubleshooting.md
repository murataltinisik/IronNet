# Troubleshooting

Symptom first, then the usual causes in the order to check them. Many of these are found by
`/ironnet:check` (the script `scripts/ironnet-check.cs`); run it before reading code.

## 403 for everyone, administrators too

1. **The permission has no seed row.** `[RequirePermission("Orders.Create")]` names a permission
   that is not in `AuthorizationSeed.cs`, so no role and no user can hold it. Add the row with a new
   fixed GUID (never `Guid.NewGuid()` in seed data).
2. **The row exists but the migration was not made or applied.** Roles and permissions come from
   `HasData`: `dotnet ef migrations add …` then `dotnet ef database update`.
3. **The name differs.** `Orders.View` in the request, `Order.View` in the seed. Permission names are
   compared exactly.
4. **The role list.** `[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]` refuses a user who has the
   permission but none of the roles. The template's administrator from `Seed__Admin__*` has
   `SUPER_ADMIN` and every permission that existed when it was seeded.
5. **The token is older than the change.** With permission versions, the old token gets 401 and
   is renewed; without them the new permission applies on the next sign-in.

## 401 right after signing in

- The session was ended (logout on another device, ban, session revoked): `SessionBehavior` and
  `UserVerificationBehavior` refuse the token. Sign in again.
- The JWT secret or issuer differs between the instance that issued the token and the one checking it
  (several instances with different `.env`).
- `[RequireTwoFactor]` (or `TwoFactor:RequiredForRoles`) and the token has no two-factor claim.

## 500 when called anonymously

- **`[AllowAnonymousRequest]` on a request whose handler reads `ICurrentUserService`.** `UserId` is
  null, `Guid.Parse` throws. Either the request is not anonymous, or the handler must handle "no user".
- An anonymous endpoint that reaches a service needing a user (audit, per-user cache key).

## The API does not start: "options validation failed" or similar

Settings are validated when the host starts and every problem is listed with its configuration path
(`IronNet:Services:Jwt:Secret`…). Usual causes:

- `.env` was not created from `env.example.txt`, or it is not next to the API project.
- An environment variable uses `:` or a single `_`: the form is `IronNet__Services__Jwt__Secret`.
- The JWT secret is shorter than 32 bytes, the encryption key is missing, the SMTP sender is empty.
- A package was added (`AddIronNet…`) whose section does not exist yet: see `setup.md` for its keys.

## IRN warnings on build

Fix them; they are run-time failures found at compile time (`pipeline.md` → Analyzers).

- **IRN001**: a `{Name}` in a cache key that is not a public property of the request. Rename the
  placeholder or add the property; otherwise every caller shares one key.
- **IRN002**: a `[CacheRemove]` key that no `[Cacheable]` produces. Usually a typo or a plural/singular
  mismatch (`Order` vs `Orders`); the list then stays stale.
- **IRN003 / IRN004**: add `IIdempotentRequest` / `IRecaptchaRequest` to the request.
- **IRN005**: `[AllowAnonymousRequest]` together with a role or permission. Choose one.
- **IRN006**: your own pipeline behavior has `where TRequest : IRequest<TResponse>` or
  `where TResponse : class`; MediatR then skips it for `ICommand<bool>`, `IRequest<int>`… Use
  `where TRequest : notnull` only.

## A list shows another user's rows

1. **No scope.** The handler filters by the caller but passes the client's filter alone:
   `Fields.Filter(request.Filter)`. An `or` in the filter widens it. Use
   `Fields.Filter(request.Filter, x => x.UserId == userId)`.
2. **Cached without `PerUser = true`.** `[Cacheable("Orders-mine-page-{Page}")]` without `PerUser`
   gives every caller the first caller's page. A `{UserId}` route value is not enough when the handler
   replaces it with the caller's id for non-administrators.
3. **A user id from the request** that the handler trusts without checking it is the caller's, or that
   the caller may see other users.

## A change is not saved

- The request is `IRequest<T>`, not `ICommand<T>`: only commands run in the transaction that saves.
- The entity was read with `enableTracking: false` and changed without `UpdateAsync`.
- The handler calls `SaveChangesAsync` itself and the transaction fails or saves twice: remove it.

## The response shows the key, not the text (`Exceptions.Order.NotFound`)

The key is not in that language's `lang/{lang}.json`. Lookup is exact and case-sensitive:
`Exceptions.order.NotFound` is not `Exceptions.Order.NotFound`. Add the key to **every** language file;
a key missing in one language shows only for that language.

## A list is stale after a create, update or delete

The command has no `[CacheRemove]` whose prefix matches the list's `[Cacheable]` key, or its prefix is
spelled differently (IRN002). Keys of one feature should share one prefix (`Orders-…`), and the
command removes it with `[CacheRemove("Orders", true)]`. A prefix that is the start of another
feature's prefix (`Order` and `OrderLines`) clears both.

## 400 on `?filter=` or `?sort=`

`Exceptions.Filter.Invalid`: the field is not in the feature's `QueryFields`, it is spelled as the
entity's property and not the DTO's name, a string is not in single quotes, or the operator does not
fit the type (`contains` on a number). The parser's message with the position is in `errors`.

## Uploads are refused

- Larger than `MaxFileSizeBytes` (10 MB by default) or ASP.NET's own multipart limit.
- The extension is blocked or not in `AllowedExtensions`; configuration arrays are **added** to the
  defaults, so change them with `PostConfigure<StorageOptions>`.
- The content does not match the extension (`Exceptions.Storage.ContentMismatch`), or it is an
  executable, which is always refused.

## 409 or 429 on repeated calls

- 409 with `[Idempotent]`: the same idempotency key is still running. 409 from `EnsureFor` in payments:
  the paid amount or order differs from the stored order.
- 429: `[RateLimit]` or the default limit. Lists the admin panel polls should have `[SkipRateLimit]`.
  Behind a reverse proxy, list it in `IronNet:Services:Proxy`, or every client looks like the proxy's
  IP and shares one limit.
