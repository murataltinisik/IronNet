---
description: Removes an IronNet feature cleanly: files, registrations, seed rows, language keys, Client screen, and a migration with a warning
argument-hint: "<Feature or Entity>"
---

Remove the feature `$ARGUMENTS` from this IronNet solution, using the `ironnet` skill.

1. Find everything that belongs to it (as in `/ironnet:rename`, step 1) and everything outside it that uses it: other
   entities' navigation properties and foreign keys, other features' rules or queries, jobs, event handlers, the Client.
   Show both lists and ask for confirmation before deleting anything; stop if other features still depend on it and
   say what would break.
2. Delete its files and remove its registrations (DbSet, repository DI, mappings, menu and routes in the Client), its
   language keys from every `lang/*.json`, and its permission rows from the seed (removing a seed row deletes the
   permission and its role grants in the migration: say so).
3. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Build the Client when it changed.
4. The migration drops the table and its data. Create it only if the user agrees, show the `DropTable` lines, and suggest
   a backup or an export (`/ironnet:import-export`) of the data first. Never apply it without asking.
