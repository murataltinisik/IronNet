---
description: Finds breaking API changes between two branches of an IronNet solution and suggests versioning
argument-hint: "[base branch or commit; default: main]"
---

Compare this IronNet API with `$ARGUMENTS` (default `main`, or `master` when there is no `main`), using the
`ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/web.md` (API versions, OpenAPI).

1. Read the diff of the controllers, requests and responses (`git diff <base> -- '*Controllers*' '*Features*'`), or
   build both and compare their OpenAPI documents when the solution exposes one.
2. List breaking changes: removed or renamed routes and actions, changed HTTP methods, removed or renamed request or
   response fields, fields that became required, changed types or enum values, new permissions on existing
   endpoints, changed status codes and error keys.
3. List the safe changes too (new endpoints, new optional fields) in one line each.
4. For each breaking change suggest a fix: keep the old shape, or a new API version (`AddIronNetApiVersioning`) with the
   old one marked deprecated, and what the Client must change.
Change nothing; report findings in order of risk, each with file:line and the fix, and fix only what the user then asks.
