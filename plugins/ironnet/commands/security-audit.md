---
description: Audits an IronNet solution for security holes: anonymous endpoints, missing ownership checks, rate limits, uploads, secrets, CORS
argument-hint: "[solution folder]"
---

Audit this IronNet solution's security, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pipeline.md`,
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pitfalls.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` first, and run the checker (`/ironnet:check`).

Check, with file:line for every finding:
1. Every anonymous endpoint (`[AllowAnonymous]` / `[AllowAnonymousRequest]`): is it meant to be public, rate limited,
   protected by CAPTCHA where it sends mail or SMS (register, reset password, contact), and free of user enumeration?
2. Object-level access: every query and command that takes an id loads the record with the caller's scope (owner,
   tenant, role), not just by id. Lists that depend on the caller have the scope and `PerUser = true`.
3. Write permissions on queries, read permissions on commands, `[RequireRole]` without a permission where the template
   uses both, permissions that are seeded but given to every role.
4. Input: `[NoSanitize]` only on signed raw data, `QueryFields` without secret fields, uploads limited by size and type
   and stored outside the web root, no raw SQL with string concatenation.
5. Secrets and settings: keys in `appsettings*.json` or git history, JWT secret length, `KnownProxies`, HTTPS/HSTS, CORS
   origins, the seed admin's default password, error responses that show stack traces.
6. External calls: payment callbacks verified before use, webhooks signed, outgoing URLs from users limited (SSRF).
Change nothing; report findings in order of risk, each with file:line and the fix, and fix only what the user then asks.
