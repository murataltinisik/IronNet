---
description: Adds a field to an existing IronNet entity in every layer: configuration, requests, validators, mapping, filters, Client, migration
argument-hint: "<Entity> <Name:type[?]> [more fields, e.g. Product Discount:decimal Note:string?]"
---

Add the fields `$ARGUMENTS` to an existing entity of this IronNet solution, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` first. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Find the entity and everything that uses it: its configuration, Create / Update commands and validators, responses
   and DTOs, mapping profile, `QueryFields`, rules, controller docs, seed data, and the Client's types, forms and lists.
2. Decide and state briefly for each field: required or optional (`?`), length for strings, precision for decimals,
   default for existing rows (a required column on a table with rows needs one), whether the user may set it in Create
   and Update, whether it may be filtered and sorted (never secrets or hashes), and whether it is personal data
   (`[PersonalData]`, `[Encrypted]`).
3. Change every place found in step 1, in the solution's style. New validation messages and texts are language keys in
   **every** `lang/*.json` (and the Client's languages).
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Build the Client too (`npm run build`) when it changed.
5. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees. A required field without a default on a table with rows fails at `database update`: say so.
