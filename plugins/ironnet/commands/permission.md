---
description: Adds a permission the right way: fixed-id seed row, role grants, the attribute on the request and the Client check
argument-hint: "<Plural>.<Action> [roles, e.g. Orders.Refund SUPER_ADMIN FINANCE]"
---

Add the permission `$ARGUMENTS` to this IronNet solution, using the `ironnet` skill.

A permission without a seed row answers 403 to everyone, administrators included. This command adds every part.

1. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/template.md` (Roles, permissions, seed) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pitfalls.md` (Migrations and seed).
   When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.
2. The name is `{Plural}.{Action}`: `List` for lists and lookups, `Read` for one record, `Create`, `Update`, `Delete`,
   `Restore`, or a verb of the operation (`Approve`, `Refund`, `Export`). Refuse other shapes (`ViewOrders`,
   `orders.read`) and say why: Studio's Generator, the template and the Client use this shape.
3. In `{Ns}.Infrastructure/Seed/AuthorizationSeed.cs`: a permission row with a **new fixed GUID** (generate one now and
   write it as a literal; never `Guid.NewGuid()` in seed data, never change an existing id). There are no role-permission
   rows: users hold permissions themselves, and `AdminSeeder` grants them only to an administrator it creates. Ask right
   after the command whether the existing administrators (`SUPER_ADMIN` users, or the roles given) should get it; if
   yes, the migration gets the grant step (`template.md` → Granting new permissions to the administrators).
4. Put `[RequirePermission("<name>")]` on the requests that need it (ask which, if not given), with `[RequireRole(...)]`
   only when the feature's other requests use roles too.
5. Language keys for the permission's display name if the solution lists permissions with texts (look at an existing
   permission's keys and add the new one to **every** `lang/*.json`).
6. If the Client is in or next to the solution, add the permission to the Client's permission checks for the screen
   or button it guards (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/client.md` → Rules).
7. Run the checker (`/ironnet:check`), then offer the migration (`dotnet ef migrations add Add<Name>Permission -p {Ns}.Infrastructure -s {Ns}`).
   Remind that signed-in users get the permission in their next token (sign in again or refresh).
