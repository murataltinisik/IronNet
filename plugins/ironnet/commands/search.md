---
description: Adds full-text search to an IronNet entity with the search index, filters and permission-scoped results
argument-hint: "<Entity> [fields to search]"
---

Add full-text search to `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` (Full-text search).
For search by meaning rather than words, use `/ironnet:add-ai` with search instead and say so. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. `AddIronNetSearch(...)` and `UseIronNetSearch` as the reference shows, if not set up.
2. Mark the entity (`[SearchIndex]`, `[Searchable]` on the searched fields, `[SearchFilter]` on the fields results are
   limited by, `[SearchStored]` for what the result shows). Never index secrets or other users' private fields.
3. A search query with the list permission that limits results to what the caller may see (owner, tenant, status)
   through search filters, not after paging. Re-index existing rows once (say how).
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
