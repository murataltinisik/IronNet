---
description: Checks an IronNet solution before it goes live: secrets, proxies, HTTPS, Redis, provider test modes, migrations, KVKK
argument-hint: "[solution folder]"
---

Check this IronNet solution for production, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/deployment.md`
(Checklist before going live) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` first.

Go through the checklist against the solution and report each item as ok, missing or to check on the server:
1. Secrets: JWT secret, encryption keys, database and provider passwords only in `.env` / environment / a vault; none in
   `appsettings*.json` or git history (`git log -p -S` for obvious ones). `env.example.txt` lists every key empty.
2. Behind Nginx or a load balancer: `IronNet:Services:Proxy:KnownProxies` / `KnownNetworks` and `AddIronNetWeb(configuration)`,
   HTTPS and HSTS, CORS limited to the Client's address.
3. More than one instance: the Redis cache (sessions, rate limits, `[SingleInstance]` locks, caches) instead of memory;
   background jobs and the outbox on a shared store.
4. Providers: `UseTest` / sandbox URLs off for payments, cargo, e-invoices and SMS where the user means to go live, and
   callback / webhook URLs on the public domain, not `localhost`.
5. Database: migrations applied by a deliberate step (not at every startup unless that is the plan), backups, the seed
   admin's password changed after the first sign-in.
6. Logging and errors: no request bodies with personal data, the error mail / alerts configured, health checks.
7. KVKK / GDPR: the personal-data endpoints the template has, retention of logs and deleted records.
Change nothing; list the fixes in order of risk.
