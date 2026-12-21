# Pitfalls

Mistakes that compile and fail at run time, or leak data.

## Pipeline and data

- **A write in a query is lost.** Only `ICommand<T>` runs in the transaction that saves. Do not
  call `SaveChangesAsync` to "fix" it. Make the request a command.
- **A per-user list without a scope shows everyone's rows.** Filter by the current user in the
  repository call, and pass that filter as the scope: `Fields.Filter(request.Filter, x => x.UserId == userId)`.
  A filter ANDed after the client's (`client || mine`) is not a scope.
- **A per-user list cached without `PerUser = true` serves one user's page to the next.** A route value
  such as `{UserId}` in the key is not enough when the caller can choose it.
- **`[AllowAnonymousRequest]` on a request that reads the current user** returns 500 for anonymous calls.
  Analyzer IRN005 flags it next to role and permission attributes.
- **Cache keys:** `[CacheRemove("Orders", true)]` removes every key that starts with `Orders`, so a
  prefix shared with another feature (`Order` vs `OrderItems`) removes both. Do not use the
  `ironnet:` prefix: the framework keeps user status and sessions under it.
- **Filter field names are the DTO's names** (`firstName`), not the entity's (`Name`). List only
  fields the DTO shows. Never list password hashes, tokens or codes.
- **Pipeline behaviors you write** need `where TRequest : notnull` and no `class` constraint, or
  MediatR skips them for `bool`/`Guid` responses (IRN006).
- **Two requests must not run at once** (charging an order, decreasing stock): `[SingleInstance("orders:{OrderId}")]`,
  not a check-then-set in the handler. `[Idempotent]` answers a retried request with the first response;
  `[SingleInstance]` makes a different request wait or get 409. Code outside requests uses `IDistributedLock`,
  never `SetIfNotExistsAsync` + `RemoveAsync` (an expired holder deletes the next holder's lock).
- **Several steps that must all happen or be undone** (stock, payment, shipment): a `Saga<TData>` with
  compensations, not a long command handler. Saga steps run at least once: pass `ctx.IdempotencyKey`
  to payment calls; start the saga with `StartAsync` inside the command so it starts only on commit.
- **Plan limits are not checked by hand**: `[ConsumesQuota("Invoices")]` on the command (atomic, rolled back with
  it), `[RequiresPlanFeature("Exports")]` for features; never `if (count >= 20) throw`. A metric that is a live
  count (users) needs an `IUsageCounter`; a metric missing from a plan's `Limits` means "not included", `-1` unlimited.
- **Do not cache lists of rows the framework writes outside commands (audit logs, logs, verification
  codes)**: no `[CacheRemove]` can clear them, so the page is stale until it expires.

## Storage (`IStorageService`, `IronNet.Storage`)

- API: `SaveAsync(stream, fileName, newFileName, subFolder?)` returns a `FileResult`. Store
  `FileResult.RelativePath` (not `FileLocation`, an absolute path) and pass it to `GetAsync`,
  `DeleteAsync` and `ExistsAsync`. `FileSize` is the saved size.
- `subFolder` is **one** level: `/` and `\` are removed, so `releases/{id}` becomes `releases{id}`.
  Put the rest in `newFileName`, or use one folder per feature.
- `MaxFileSizeBytes` defaults to **10 MB**.
- `BlockedExtensions` defaults to `exe, dll, com, bat, cmd, msi, ps1, sh, cgi, pl, py, php…, html,
  htm, svg, js, mjs, hta, config`. **Configuration arrays are appended to the defaults, not replaced**:
  `"BlockedExtensions": ["php"]` in appsettings keeps every default. To shorten the list, set it in
  code: `services.PostConfigure<StorageOptions>(o => o.BlockedExtensions = [...])`.
- **Executables are always refused**, whatever the extension and options: files starting with a
  Windows PE (`MZ`), ELF or Mach-O header. Installers such as `.exe` and `.AppImage`, and Linux/macOS
  binaries, cannot go through `IStorageService`. With `VerifyFileContent` (default on), the first
  bytes must also match a known extension's signature.
- ASP.NET limits multipart bodies separately (`FormOptions.MultipartBodyLengthLimit`, about 128 MB;
  Kestrel `MaxRequestBodySize`, about 30 MB). Raise both for large uploads, or use
  `[RequestSizeLimit]` / `[RequestFormLimits]` on the action.
- For very large files on S3/Azure, upload straight from the browser: `CreateUploadAsync`, then
  `ConfirmUploadAsync`, which runs the same checks.

## Language files

- `Translate` returns the key itself when it is missing, so a typo compiles and users read
  `Validations.Users.Register.Name.Required`. Use the key the language file has.
- A value that names another key (`"Required": "Validations.Auth.Email.Required"`) is not followed:
  users see that name. Copy the text.
- `"must be {0} characters"` needs the value: `Translate("…InvalidLength", 8)`, or
  `string.Format(Translate(...), code)` for mail bodies. Without it users see `{0}`.
- Login validators check only presence and an upper bound; the password policy belongs to
  register and password changes, or older accounts cannot sign in.

## Configuration

- Settings are validated at startup: the host stops and lists every problem by its configuration
  path. Read that message before changing code.
- Secrets in environment variables use `__`: `IronNet__Services__Jwt__Secret`.
- Your own options: `services.AddIronNetOptions<MyOptions>(configuration, "My:Section")` with
  `IValidatedOptions`.

## Migrations and seed

- Seed ids are fixed. A new `Guid.NewGuid()` in seed data makes every migration delete and
  re-insert the rows.
- A new permission without a seed row returns 403 for everyone, administrators included.
- A seed row alone still returns 403 to the administrators of an existing database: `AdminSeeder` grants
  permissions only when it creates the administrator. Grant new ones in the migration (`template.md` →
  Granting new permissions to the administrators) when the user wants it.

## Billing, collaboration, AI and cargo

- Limits belong in `[ConsumesQuota]`, not in a `CountAsync` + throw in the handler: two parallel requests both
  pass the count. The attribute takes the unit atomically inside the command's transaction.
- `IComments` / `IAttachments` / `IActivityFeed` check authorship, not whether the user may see the record:
  load the record with its own rules first, or any id can be commented on or read.
- `ApplyIronNetCollaboration()` goes before `ApplyIronNetMultiTenancy` / `ApplyIronNetConventions`, or the
  rows get no tenant or soft-delete filter.
- Comments, attachments and `EfVectorStore` rows are saved by the command's transaction. In a background job
  nothing saves them unless the job calls `IUnitOfWork.SaveChangesAsync`; in a query they are lost.
- Notify mentions in an `INotificationHandler<CommentAdded>` (outbox, after commit), not in the command handler.
- AI keys never go to `appsettings.json`: `.env`, environment or a vault. Anthropic has no embeddings: semantic
  search needs `Embeddings` with OpenAI or Ollama, or `ISemanticIndex` fails to resolve.
- `ISemanticIndex` knows no permissions or tenants: filter hits, and use one collection per tenant.
- A model's output is input: validate what `ExtractAsync<T>` returns before saving it; cap model calls with
  `[ConsumesQuota]` / `[RateLimit]`, every call costs money.
- A refused shipment is `ShipmentResult.Succeeded == false`, not an exception; `CargoProviderException` means
  the carrier was unreachable. Track shipments from a recurring job, not on page views.
- The carrier, e-invoice integrator and NVİ clients were not tested against live services: run them on the
  provider's test environment first.
