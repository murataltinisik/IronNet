---
description: Adds a runtime setting to an IronNet API: an options class that can be changed without a restart, with an admin endpoint
argument-hint: "<SettingsName> <Field:type=default ...>"
---

Add the runtime setting `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/web.md` (Runtime settings) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. `AddIronNetRuntimeSettings<TContext>` and `ApplyIronNetRuntimeSettings()` if not registered (migration).
2. An options class with defaults and validation; code reads it through `IOptionsMonitor` / `IOptionsSnapshot` so a
   change applies without a restart (not `IOptions`, which never changes). Secrets never become runtime settings.
3. Read and update endpoints behind their own permissions (seeded), the change written to the audit log, and the
   Client's settings screen when the Client exists; texts in every language.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
