---
description: Adds a relation between two IronNet entities: foreign key, configuration, join entity for many-to-many, DTOs and Client select
argument-hint: "<Entity> <OtherEntity> <1-1|1-n|n-n> [required|optional] [on delete: restrict|cascade|set-null]"
---

Add the relation `$ARGUMENTS` in this IronNet solution, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` first. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Decide and show briefly: which side holds the foreign key, required or optional, delete behavior (default
   `Restrict`; cascade only when the user asks, and never from a user-owned table into shared data), and for n-n the
   join entity (a real entity with its own Id when it carries data or needs auditing).
2. Entities and configurations: foreign key property, navigation properties, `HasOne/WithMany` (or the join entity),
   index on the foreign key. Soft delete: rows pointing at a deleted parent must still load; say how lists show them.
3. Requests and rules: the foreign key in Create/Update, a rule that the referenced row exists (and is visible to the
   caller: owner, tenant), validator, exception with language keys in every `lang/*.json`. Delete of the parent:
   a rule that refuses it while children exist, unless cascade was chosen.
4. Queries: the related name in list and detail DTOs through the mapping (projection, not lazy loading), a filter
   on the foreign key in `QueryFields`.
5. Client (when present): the field as a searchable select fed by the other entity's list or lookup endpoint, the
   column in the list. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
