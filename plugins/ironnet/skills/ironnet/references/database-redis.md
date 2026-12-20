# Database and Redis: the tools and what IronNet keeps there

The Database and Redis windows of IronNet Studio (also the standalone apps **IronNet Database** and
**IronNet Redis**) are where users look at data. Point them there for inspection; for scripted work
use `sqlcmd` / `psql` / `redis-cli` with the connection strings from `.env`. Ask before writing to a
database or Redis that is not clearly a local development one.

## IronNet Database

- Engines: SQL Server, PostgreSQL, MySQL, MariaDB, SQLite, CockroachDB, TimescaleDB, TiDB,
  YugabyteDB, Supabase, Neon, Azure SQL, Percona, SingleStore, PlanetScale.
- Connection: host, port, user, password (kept in the OS keychain), database; "Encrypt connection",
  "Trust server certificate", and **"Live server (ask before every write)"** for production.
- Tree → table: Data / Details / DDL; right-click: Open data, Select top 100, New query console, Design
  table, Import into this table, Copy SELECT, Empty table, Drop table.
- Data grid: edits stay pending until **Apply** (one transaction) or Discard; tables without a primary
  key are read-only. Column filters, WHERE box, multi-column sort, export (CSV, JSON, Excel, Markdown,
  INSERT, C#), test data.
- SQL console: Ctrl+Enter runs the statement or selection; history, saved queries, EXPLAIN, dry run
  (rolled back), `:parameters`, several results; AI bar: write, explain, fix SQL.
- Tools: ER diagram, visual query, schema/data compare with a sync script, **EF Core** (migrations vs.
  database, tables ↔ entities, generate an entity), import (CSV/TSV/JSON/XLSX), backup / restore,
  sessions, table designer. Right-click a table → "Generate sample data" (foreign keys from real rows).

### Tables of an IronNet project

The template's tables: `Users`, `Roles`, `Permissions`, `UserRoles`, `UserPermissions`,
`ApiKeys`, `AuditLogs`, `Logs` (Serilog), `LoginHistories`, `Backups`,
`BlacklistedIps`, `UserSettings`, `UserMetaDatas`, `MetaDataKeys`, `VerificationCodes`, and
`__EFMigrationsHistory`. Packages add their own when mapped (`OutboxMessages`, `InboxMessages`,
background jobs, `EntityChanges`, `RuntimeSettings`, notifications, workflow transitions…).
Soft-deleted rows stay with `IsDeleted = 1`; the API hides them through the query filter, the
database does not. Roles and permissions come from the migration (`HasData`): edit
`AuthorizationSeed.cs` and add a migration, never insert permission rows by hand.

## IronNet Redis

- Connection: host, port, ACL user, password, database, TLS; Sentinel and cluster.
- Tabs: **Browser** (pattern search `user:*`, add/rename/TTL/delete; values as text, JSON, Base64, hex,
  gzip, MessagePack, Protobuf; streams), **IronNet** (signed-in sessions with End session, `[Cacheable]`
  entries by feature with Clear, refresh tokens, maintenance mode), CLI, Pub/Sub, Monitor, Memory
  (by prefix or type, biggest keys, keys without TTL), Tools (bulk TTL or delete by pattern with a
  preview, JSON export/import), Lua, Server (stats, slow log, INFO). Alerts for memory, clients,
  evictions and hit ratio.

### Keys IronNet writes

| Key | What |
|---|---|
| `ironnet:user-status:{userId}` | The account status the auth checks read (active, locked). `Users:{id}` in builds before 1.0.0 |
| `ironnet:user-sessions:{userId}` | The user's sessions and devices |
| `ironnet:lock:{name}`, `ironnet:lock-fence:{name}` | A held `IDistributedLock` / `[SingleInstance]` (owner token) and its fencing counter. Never delete a lock by hand while its job runs |
| `RefreshToken:{sha256}`, `RefreshToken:{sha256}:used` | Refresh tokens by hash; `:used` detects reuse |
| `RefreshTokenFamily:{familyId}`, `…:revoked` | One family per signed-in device; a revoked family loses access |
| `PermissionVersion:…` | Role/permission version; older tokens get 401 and renew |
| `RateLimit:{request}:…`, `RateLimit:Ban:{request}:…`, `RateLimit:Violations:{request}:…` | Rate limits and bans per client |
| `bruteforce:{hash}:…` | Failed sign-ins |
| `TwoFactor:{userId}:used:…` | Two-factor codes already used (replay protection) |
| `Impersonation:{session}` | Active admin impersonation sessions |
| `Idempotency:v2:…` | Stored responses of `[Idempotent]` requests |
| `Maintenance:status` | Maintenance mode |
| `{Plural}-page-{Page}-size-{Size}…`, `{Plural}-lookup`, `{Plural}-{Id}` | `[Cacheable]` responses; filter/sort hash appended; per-user keys carry the user |
| `tenant:{id}:…` | Keys of a tenant in multi-tenant apps |

The project's own keys are in `Business/CacheKeys.cs` (a `partial` of IronNet's `CacheKeys`).

### Debugging with Redis

- "Everyone signed out" or "a user still has access after a ban": look at
  `ironnet:user-status:{id}` and `ironnet:user-sessions:{id}`.
- A stale list: find the `[Cacheable]` key; if a create/update does not remove it, the command's
  `[CacheRemove]` prefix is wrong. Never fix it by flushing Redis in production: that signs everyone
  out (sessions and refresh tokens are there too).
- Clear one feature's cache: delete by pattern `{Plural}-*` (Redis → Tools), not `FLUSHDB`.
- Never delete keys starting with `ironnet:`, `RefreshToken`, `PermissionVersion` or `Maintenance`
  to "fix" the cache.
