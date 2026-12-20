---
description: Renames an IronNet feature or field in every layer, with a migration that keeps the data
argument-hint: "<Old> <New> [entity or Entity.Field]"
---

Rename `$ARGUMENTS` in this IronNet solution, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md`.

1. Find every use: entity, configuration, DbSet, repository and its interface, feature folder and namespaces, requests,
   handlers, rules, exceptions, mapping, `QueryFields`, controller and routes, cache keys (`[Cacheable]` /
   `[CacheRemove]` prefixes), permission names and their seed rows, language keys in every `lang/*.json`, and the
   Client (API calls, types, pages, routes, menu, texts, permission checks). List them before changing anything.
2. Ask before renaming what other systems may depend on: routes (clients, mobile apps; suggest keeping the old route
   with `[Obsolete]` or an API version), permission names (users' roles keep the same permission ids: change the name in
   the seed row, never the id).
3. Rename everything in the list. Keep seed ids unchanged.
4. Create the migration and read it: EF often writes a rename as drop + add, which loses the data. Replace those with
   `RenameTable` / `RenameColumn` (and `RenameIndex`) so the data stays, then show the user the final migration.
5. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Build the Client when it changed. Run `dotnet test` if there are tests.
