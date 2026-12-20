---
description: Adds CSV / Excel import and export to an IronNet entity, with per-row errors and safe cells
argument-hint: "<Entity> [import] [export]"
---

Add import and export for `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md`
(Import and export (CSV, Excel)) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/upload.md`. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. `AddIronNetDataExchange(configuration)` if it is not registered. A row class with `[ExchangeColumn]` headers as
   language keys and `[ExchangeIgnore]` for what must not leave or enter; never secrets, hashes or other users' data.
2. Export: a query with the entity's list permission (or its own `<Plural>.Export`) and the same scope and filters as
   the list, returning the file; an empty list gives a template to fill in.
3. Import: a command with `<Plural>.Import` (seed it), the upload as a stream as in `upload.md`, `ImportAsync<TRow>`,
   400 with row, column and message when the file is invalid, then the same rules as Create (duplicates, foreign keys)
   for every row before anything is saved; all rows in one transaction. Say what happens to existing rows (skip,
   update by a key column, or refuse) and ask if unclear.
4. Language keys for headers and errors in every `lang/*.json`. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
