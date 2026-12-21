---
description: Adds a complete IronNet feature (entity, configuration, repository, commands, queries, rules, controller, permissions, language keys, migration) to the current solution
argument-hint: "<Entity> [fields, e.g. Name:string Price:decimal IsActive:bool]"
---

Add the feature `$ARGUMENTS` to this IronNet solution, using the `ironnet` skill (load it first).
Its files are under `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/`.

Ask **first, right after the command**, before writing anything (one round, with the question tool when there is
one; skip a question the user's message already answers, and under `/ironnet:system` use the plan's answer):

- **Administrators:** "Should the feature's new permissions (and its new role, if any) be granted to the existing
  administrators (`SUPER_ADMIN` users)?" Options: yes (recommended: otherwise they get 403 until someone grants them),
  or no, only the seed rows.
- **Client:** only when an IronNet Client is in or next to the solution (or `.ironnet/backend.json` points here):
  "Run `/ironnet:client-sync` when the feature is done, so the Client gets its screen?" Options: yes, or no.

Then:

1. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/feature.md`. If the solution came from
   the Web API template (`{Ns}.Business/Features/Users` exists, or the user says so), read
   `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/template.md` too. When the solution is not in the working folder, write every
   file (path and code) in the answer instead, in the template's shape.
2. When the solution is here, read one existing feature of this solution end to end (the one with the most operations) and copy
   its style: attribute order, roles, comments, mapping, controller XML docs. The solution's own
   style wins over the example's.
3. When the request does not say, decide and state briefly: fields and their lengths, which roles may
   call it (the template: `SUPER_ADMIN` plus the role of its area), whether the list is limited to the
   caller (then the scope and `PerUser = true`), and which fields may be filtered and sorted (never
   secrets or hashes). Ask only if the entity's purpose is unclear.
4. Write every file of the checklist in `conventions.md`: entity, configuration, DbSet, repository and
   its registration, exceptions, rules, Create / Update / Delete / Restore commands with validators,
   GetById / GetPaginate (and GetLookup if others will pick it) queries with `QueryFields`, mappings,
   controller, permission rows with new fixed GUIDs in `AuthorizationSeed.cs`, language keys in
   **every** `lang/*.json`.
5. `dotnet build` with no IRN warnings, then `/ironnet:check` on the solution. Fix what they report.
6. Offer the migration command (`dotnet ef migrations add Add<Plural> -p {Ns}.Infrastructure -s {Ns}`);
   run it only if the user agrees or asked for it. If the administrators get the permissions, add the grant step to
   that migration once it is created (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/template.md` → Granting new permissions to the
   administrators) and say that signed-in administrators get them in their next token; if the migration is not
   created now, say the grant step goes into it.
7. If the user said yes to the Client, run the steps of `${CLAUDE_PLUGIN_ROOT}/commands/client-sync.md` for this feature and show
   its changes. Otherwise mention `/ironnet:client-sync` in one line when a Client exists.
