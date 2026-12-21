# What the IronNet Web API template already has

A project made from the template (namespace `{Ns}`, the reference app is IronNet.TestAPI) starts
with the features below. **Use them; do not write a second login, user table, role system or
session store.** Read the existing file before changing one.

## Features and routes

All routes are `api/v1/{Controller}`. Lists are `GET page/{page}/size/{size}?filter=&sort=`.

| Controller | Routes | Notes |
|---|---|---|
| `Auth` | `login`, `register`, `two-factor-verify`, `refresh-token`, `logout`, `forgot-password`, `reset-password` (all POST) | JWT + rotating refresh tokens; login records a `LoginHistory` and starts a Redis session |
| `Users` | list, `lookup`, CRUD + `restore`, `{id}/password`, `me/email/verification`, `me/email/verify`, `me/email/change`, `me/email`, `me/personal-data`, `{id}/personal-data`, `{id}/personal-data/erase` | KVKK export and erase |
| `Roles`, `Permissions`, `MetaDataKeys` | list, `lookup`, CRUD + `restore` | |
| `UserRoles`, `UserPermissions` | POST, DELETE `{id}` | Assigning roles and permissions to users |
| `UserSessions` | list, `{historyId}/logout` | Active sessions from Redis, not the database |
| `LoginHistories` | list | The caller's own history (`PerUser` cache) |
| `ApiKeys` | list, POST, `{id}/status`, `send-code`, `{id}/regenerate` | Keys are `prefix.secret` in `X-Api-Key` |
| `AuditLogs` | list, `user/{userId}/…`, `export` | Written by `AuditBehavior` for `[AuditLog]` requests |
| `Logs` | list, `export` | Serilog writes to the `Logs` table (MSSqlServer sink) |
| `Backups` | POST, list, `{id}/download` | One zip: database export plus `wwwroot` and storage |
| `BlackListIps` | list, POST, DELETE, `restore` | Checked by `IpBlacklistMiddleware` on every request |
| `UserSettings`, `UserMetaDatas` | per-user lists, POST, DELETE | |
| `VerificationCodes` | list, `by-user/{userId}/…` | Codes made by `IVerificationCodeService` |
| `SystemControl` | `info`, `maintenance/enable`, `maintenance/disable` | |

## Roles

Seeded in `Infrastructure/Seed/AuthorizationSeed.cs` with fixed ids:

- `SUPER_ADMIN`: everything.
- `SYSTEM_MANAGER`: logs, backups, blocked IPs, metadata keys, maintenance.
- `USER_MANAGER`: users and their sessions.

Permissions are `{Plural}.{Action}`. New features usually require `SUPER_ADMIN` plus the role whose
area they belong to, and their own permissions.

### Granting new permissions to the administrators

A request checks both the role and the user's own permission rows (`UserPermissions`); there are no role-permission
rows, and `SUPER_ADMIN` does not skip the permission check. `AdminSeeder` gives every permission **only when it
creates the administrator**, so the administrators of an existing database get 403 from a new feature until its
permissions are granted. When the user wants them granted (`/ironnet:feature`, `/ironnet:endpoint` and
`/ironnet:permission` ask), add a data step to the **same migration** that inserts the new permission rows, after the
generated `InsertData`, listing the new permission ids:

```csharp
// Administrators created before this migration get the new permissions; AdminSeeder only grants
// them to an administrator it creates.
migrationBuilder.Sql("""
    INSERT INTO UserPermissions (Id, UserId, PermissionId, CreatedAt, UpdatedAt, IsDeleted)
    SELECT NEWID(), ur.UserId, p.Id, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
    FROM UserRoles ur
    JOIN Roles r ON r.Id = ur.RoleId AND r.[Key] = 'SUPER_ADMIN'
    JOIN Permissions p ON p.Id IN ('<new id 1>', '<new id 2>')
    WHERE ur.IsDeleted = 0
      AND NOT EXISTS (SELECT 1 FROM UserPermissions up WHERE up.UserId = ur.UserId AND up.PermissionId = p.Id)
    """);
```

The `NOT EXISTS` ignores `IsDeleted` on purpose: the unique index on (UserId, PermissionId) counts deleted rows too.
`Down` needs nothing: removing the permission rows cascades to these grants. PostgreSQL: quote the names
(`"UserPermissions"`, `"Key"`), `gen_random_uuid()`, `now() at time zone 'utc'`, `false`. If the user also wants the
administrators in a **new role** of the feature, insert their `UserRoles` rows the same way. Signed-in administrators
get the permissions in their next token (sign in again or refresh).

## Services to reuse (`Business/DataAccess/Services`)

| Service | Use it for |
|---|---|
| `ICurrentUserService` (IronNet.Web) | The caller: `UserId` is a string, so `Guid.TryParse(currentUser.UserId, out var userId)` |
| `ISessionService` | Redis sessions: `StartAsync`, `RefreshAsync`, `EndAsync`, `GetAsync`, `GetActiveUserIdsAsync` |
| `IUserSessionCacheService` | The cached status entry the auth checks read. Update it when an account changes |
| `ILoginHistoryService` | `SaveAsync` records a login in its own scope, so it is kept even when the request rolls back |
| `IClaimsBuilderService` | Claims of a user (identity, roles, permissions, refresh family `fid`) for new tokens |
| `IVerificationCodeService` | `GenerateAsync`, `ValidateAsync`, `ConsumeAsync`, `ValidateAndConsumeAsync` by `VerificationCodeType` |

`Business/CacheKeys.cs` is a `partial` extension of IronNet's `CacheKeys`: add project keys there.

## Pipeline additions (`Business/Behaviors`)

- `ApiKeyVerificationBehavior`: lets `[AllowApiKey]` requests in with a valid `X-Api-Key`.
- `SessionBehavior`: refuses an authenticated request whose session was ended (logout, ban, session revoked).
- `AuditBehavior`: the `IAuditLogWriter` behind `[AuditLog]`. `[SensitiveData]` properties are masked.

They are registered in `Business/DependencyInjection.cs`, with comments explaining the order. Keep
new behaviors in that file and explain their place.

## Program.cs

Services: API versioning, JWT bearer, health checks (SQL Server, Redis), localization, storage,
geolocation, JWT, SSH, middleware, Redis cache, security, SMTP, reCAPTCHA, utilities, HTTP
defaults, web, CORS (`AllowAll`), request timeouts, `AddInfrastructureLayer`, `AddBusinessLayer`,
OpenAPI with `AddIronNet()`, Serilog.

Middleware order: exception handling → correlation id → `IpBlacklistMiddleware` → request
localization → Serilog request logging → OpenAPI + Scalar (development) → security headers → HTTPS
→ CORS → authentication → authorization → API versioning → maintenance mode → request enrichment
→ `/health` → ETags → honeypot → controllers. Order matters (for example the blacklist runs before
authentication): put new middleware next to the step it depends on and say why in a comment.

## Configuration and first run

- Secrets live in `.env` (template: `.env.example`, same keys in `env.example.txt`): `ConnectionStrings__SqlServer`,
  `ConnectionStrings__RedisServer`, `IronNet__Services__Jwt__Secret`, `IronNet__Services__Encryption__Key`,
  `IronNet__Services__Recaptcha__SecretKey`, `IronNet__Services__Mail__*`, `Seed__Admin__*`.
  A new secret goes into `.env.example` and `env.example.txt` with an empty value. Never commit `.env`.
- `AdminSeeder` creates the first administrator from `Seed__Admin__*`: the `SUPER_ADMIN` role, every
  permission, and a confirmed e-mail. It runs at startup. `dotnet run -- --seed` seeds and exits.
- Roles and permissions come from the migration (`HasData`), so a new permission needs a migration.
- The template ships **without** a `Migrations` folder. The first `dotnet ef migrations add` creates it.

## Language files

`{Ns}/lang/en.json` and `tr.json` (more languages may exist). Top-level groups: `Exceptions`,
`Validations` (the project's validator messages), `Validation` (FluentValidation's own messages),
`Responses`, `Mail` and `Reports`. Add keys in every
file, in the group the feature's other keys use.

<!-- Synced: TestAPI 7d1a4dd, Client 1ede66b -->
