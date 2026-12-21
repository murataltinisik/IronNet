---
description: Adds an enum to an IronNet solution with translated names, a lookup endpoint and a Client select
argument-hint: "<Name> <Value1,Value2,...> [Entity.Field that uses it]"
---

Add the enum `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` first. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Write it under `{Ns}.Entity/Enums` with explicit numbers (they are stored and sent as numbers; never renumber
   existing values). Add `using {Ns}.Entity.Enums;` where it is used.
2. When an entity field uses it: the property, its configuration, Create/Update requests, `IsInEnum()` in the
   validators, and the filter in `QueryFields` when lists filter by it. Existing rows need a default value in the
   migration.
3. Names: a language key per value (`Enums.<Name>.<Value>`) in every `lang/*.json`, and a lookup query that returns
   value and translated name, or the template's existing lookup pattern when there is one.
4. Client (when present): the enum as a TypeScript `const` with the same numbers, its texts in every Client
   language, a select in forms and a label in lists. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
