# IronNet Studio

IronNet Studio is the IDE for IronNet projects (Electron; Windows, macOS, Linux). It is free; its AI
runs on the user's own key or on Iron AI. When the user works in Studio, point them to the tool that
does the job instead of doing everything by hand, and use the names below. "Mod" is Ctrl on
Windows/Linux and ⌘ on macOS; shortcuts are JetBrains preset / VS Code preset (Settings → Keymap can
change them, so also give the menu path).

Claude Code cannot run Studio's tools. Write code in the same shape they produce (the Generator's
shape is below), so the user can keep using them on it.

## Where things are

- **Left:** Project, Find in Files, Commit, Migrations, Remote, NuGet, Modules, Packages, Tests, TODO,
  Extensions. **Right:** AI Assistant (Chat / Generator), Redis, Database, Docker, Endpoints.
  **Bottom:** Terminal, Run, Debug, Problems, Inspection, Profiler, HTTP.
- Command palette Mod+K; search everywhere Shift twice; settings Mod+,.
- Run Shift+F10 / F5, Debug Shift+F9 / Alt+F5, Stop Mod+F2 / Shift+F5. Before Run/Debug, Studio
  compares `.env` with `env.example.txt` and offers to fill missing keys and empty secrets.
- The "Running apps" card under the explorer starts and stops the backend and the IronNet Client and
  shows their addresses.
- C# uses Microsoft's Roslyn language server (csharp-ls without the .NET 10 runtime). Ctrl/⌘+click and
  F12 go to definition. IronNet lenses: "Go to handler", "Go to validator", "Go to command / query".
  Right-click an entity: "Create CRUD for X…", "Add property to every layer…".

## New project

File → New IronNet solution: Project (template, framework, IronNet from a folder or NuGet) →
Services (SQL Server and Redis in Docker, or the user's own) → Environment (`.env`, admin user) →
References → Migration → Docker, optionally with the IronNet Client. The same steps by hand are in
`new-project.md`.

## The Generator

AI Assistant → **Generator** tab, palette "Generator", or right-click an entity → "Create CRUD for
{Entity}…". It writes standard code from fixed templates, shows a preview (`+` new, `~` updated, `=`
exists) and never overwrites a file: it only appends controller actions, profile maps, the DI line,
the `DbSet` and the feature's seed rows.

Operations: `feature`, `entity`, `controller`, `repository`, `configuration`, `exception`, `rules`.
Options: parts (`Create`, `Update`, `Delete`, `Restore`, `GetById`, `GetPaginate`, `GetLookup`),
unique properties, permissions (with per-operation roles and open operations), caching, audit,
unit tests of the business rules (`{Ns}.Tests`, xUnit + Moq).

What it writes, so code written by hand matches it:

| | Generator's shape |
|---|---|
| Folders | `{Ns}.Business/Features/{Plural}/Commands/{Op}/` and `Queries/{Op}/`: request, validator, handler, response / item DTO |
| Commands | `[AuditLog(ActionLogType.{Action})]`, `[CacheRemove("{Plural}", true)]`, with permissions `[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]` + `[RequirePermission("{Plural}.{Action}")]` |
| Queries | `[SkipRateLimit]`; cache keys `{Plural}-page-{Page}-size-{Size}`, `{Plural}-lookup`, `{Plural}-{Id}` (30 min) |
| Permissions | `{Plural}.Create`, `.Update`, `.Delete`, `.Restore`; `{Plural}.List` for paged lists and lookups; `{Plural}.Read` for one record |
| Rules | `{Entity}BusinessRules`: `MustExistByIdAsync`, `MustBeDeletedByIdAsync`, `CannotBeDuplicate{Prop}Async`; a `Check{Name}Async` per extra exception |
| Exceptions | `{Entity}NotFoundException`, `{Entity}NotDeletedException`, `{Entity}AlreadyExistsException` (with unique); keys `Exceptions.{Entity}.{Case}` |
| Language keys | `Validations.{Entity}.{Prop}.Required`, `Validations.Common.Id.Required`, `Exceptions.{Entity}.NotFound / NotDeleted / AlreadyExists` |
| Controller | `{Ns}/Controllers/{Plural}Controller`, one action per operation folder, XML docs with response codes (401/403 with permissions, 429 on commands) |
| Configuration | table `{Plural}`, required columns, `CreatedAt`/`UpdatedAt` default `GETUTCDATE()`, `IsDeleted` false, soft-delete filter |

The controller operation also adds an action for any extra folder under `Commands/` or `Queries/`
(`Commands/Publish` → `[HttpPost("publish")]`). After a feature, Studio asks whether to create the
migration (and update the database) and suggests syncing the Client.

## Other IronNet tools in Studio

- **Migrations** window: Add migration, Update database, SQL script, Remove last, Revert database to
  here, Install dotnet-ef, Run seed (`dotnet run -- --seed`). A badge counts migrations not applied
  to the database; the migration question previews the columns and tables that change and marks
  data-losing ones.
- **Run end to end** (Generator panel): migration + database update → backend → Client sync → Client.
- **Endpoints** window: send a request (signed in as the seed admin when the endpoint needs a
  permission), export `.http`, smoke-test GET endpoints, write `docs/API.md`.
- **Modules** window: switch IronNet packages on and off (reference, `Program.cs` registration and
  `appsettings` section, with a preview).
- **Permission audit** (palette): permissions and roles used in code but missing from the seed,
  unused and duplicate seed rows; adds the missing rows with new fixed ids.
- **Before a commit:** compile errors, unsaved files, secrets in `.env`, commands without validator
  or permission, entity changes without migration, `Translate` keys missing from `lang/*.json`,
  permissions without a seed row, optionally the tests. "Commit & Push"; the pull request dialog
  writes a summary of features, endpoints, entities, migrations, permissions and tests.
- **Sync the Client** (Generator → "Sync"): endpoint files, pages, routes, menu and texts for every
  controller the Client does not call yet (`client.md`).
- **Database** and **Redis** windows: `database-redis.md`.
- Palette: "Start the environment (Docker, migrations, API)", "Project health", "Fill in missing
  translations (AI)".

## AI in Studio

The AI Assistant (Chat, Plan / Build modes) proposes change sets that are written only after
"Apply" and can be undone. The key is the user's own (Claude, OpenAI, Azure OpenAI, OpenAI-compatible
such as Ollama), set in Settings → AI, or **Iron AI**, IronNet's own paid AI (Settings → AI → Open Iron
AI; credits shown next to the model). Project decisions live in `.ironnet/memory.md` (the book icon);
it is plain Markdown in the repository, so read it when it exists: it holds the team's rules.

## Standalone apps

The Database and Redis tools are also separate downloads: **IronNet Database** and **IronNet Redis**
(same features, own settings, no IDE). **IronNet Maker** is a separate IDE for microcontroller boards
(sketches, upload, serial monitor) and has nothing to do with the Web API.
