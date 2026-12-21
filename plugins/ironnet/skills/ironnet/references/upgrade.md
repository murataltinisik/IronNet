<!-- Generated from CHANGELOG.md by scripts/build-skill.py; edit the changelog, not this file. -->
# Upgrading IronNet

What a project must change when it moves to a newer IronNet. Read every version between the one
the project uses (`IronNet*` package versions, or the DLLs it references) and the new one.
New language keys go into **every** `lang/*.json` of the project.

## 1.0.0 (21 December 2026)

### Steps

- `[CacheRemove("Users", true)]` signed every user out: users signed in before the update sign in once more; tools that scan `Users:*` for sessions scan `ironnet:user-status:*`.
- An API-key verifier must call `IApiKeyContext.MarkAuthenticated(...)` after a successful check; without it `[AllowApiKey]` requests are treated as normal user requests.
- Register `CacheRemoveBehavior` before `TransactionBehavior` (or use `AddIronNetBehaviors`).
- Clients must send `page` and `size` ≥ 1.
- Behind a reverse proxy, list it in `IronNet:Services:Proxy:KnownProxies` / `KnownNetworks` and call `AddIronNetWeb(configuration)`.
- Uploads above 10 MB or with a blocked extension are refused; adjust `IronNet:Services:Storage`.
- Pipeline behaviors written in the application (the template's `AuditBehavior`, `ApiKeyVerificationBehavior`) take `where TRequest : notnull` and no `class` constraint on `TResponse`, or MediatR skips them for `bool`/`int`/`Guid` and void requests (analyzer IRN006).
- `Replace(...)` workarounds for "The following constructors are ambiguous" after `AddIronNetStorage`, `AddIronNetSecurity` or `AddIronNetRecaptcha` can be removed.
- Existing refresh tokens, password hashes and encrypted values keep working and are upgraded on use.

### Language keys added

- `Exceptions.Filter.Invalid`
- `Exceptions.Collaboration.*`
- `Exceptions.Plan.FeatureRequired`
- `Exceptions.Quota.Exceeded`
- `Plans.{code}`
- `Exceptions.Lock.Busy`
- `Exceptions.Payment.GatewayError`
- `Exceptions.Payment.InvalidCallback`
- `Exceptions.Report.*`
- `Reports.Mail.Subject`
- `Reports.Mail.Body`
- `Exceptions.Image.Invalid`
- `Exceptions.Image.TooLarge`
- `Exceptions.Workflow.InvalidTransition`
- `Exceptions.Workflow.NotPermitted`
- `Exceptions.Workflow.CommentRequired`
- `Exceptions.Settings.NotAllowed`
- `Exceptions.Settings.Invalid`
- `Exceptions.Precondition.Failed`
- `Exceptions.Precondition.Required`
- `Exceptions.User.TwoFactorRequired`
- `Exceptions.User.PermissionsChanged`
- `Exceptions.Storage.ContentMismatch`
- `Exceptions.Storage.Infected`
- `Exceptions.Pagination.Invalid`
- `Exceptions.Request.SuspiciousInput`
- `Exceptions.Request.HttpsRequired`
- `Exceptions.Idempotency.InProgress`
- `Exceptions.ConcurrencyConflict`
- `Exceptions.RefreshToken.Invalid`
- `Exceptions.RefreshToken.Reused`
- `Exceptions.Storage.ExtensionNotAllowed`
- `Exceptions.Storage.FileTooLarge`
