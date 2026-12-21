---
description: Creates an IronNet role with a permission set: fixed-id seed rows for the role and its grants, and the Client menu
argument-hint: "<RoleName> <Plural.Action ...|copy of another role>"
---

Create the role `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/auth.md` and
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` (permissions and seed) first. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. List the permissions the role gets (expand `Products.*` to the real seeded names; refuse names that are not
   seeded and offer `/ironnet:permission` for them). Warn about powerful grants (user and role management,
   impersonation, settings, backups) and ask.
2. Seed in `{Ns}.Infrastructure/Seed/AuthorizationSeed.cs`: the role with a new fixed GUID, a role-permission row per
   permission with fixed GUIDs, in the file's style. Never change existing ids. The role name as a constant where the
   template keeps role names (`[RequireRole]`, Client `ROLES`).
3. Language keys for the role's display name in every `lang/*.json`; the Client's `ROLES` and menu `need` when menus
   should show for it.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees. The migration only inserts rows; show them.
