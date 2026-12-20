---
description: Turns an IronNet solution multi-tenant: tenant entities, query filters, tenant resolution and a migration
argument-hint: "[how the tenant is found: claim, header or subdomain]"
---

Make this IronNet solution multi-tenant, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` (Multi-tenancy)
and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/troubleshooting.md` (A list shows another user's rows).

1. Ask how a request's tenant is found (a token claim is the default), whether users belong to one tenant or several,
   and which entities are shared by all tenants (lookups, settings). List the entities that become tenant entities.
2. `AddIronNetMultiTenancy` / `UseIronNetMultiTenancy`, `ITenantDbContext` on the context, `ApplyIronNetMultiTenancy(this)`
   **before** `ApplyIronNetConventions()` (and `ApplyIronNetCollaboration()` before both), `ITenantEntity` on the listed
   entities. Unnamed query filters must become named ones; the reference says why.
3. Cache keys, `[SingleInstance]` keys and unique indexes become per tenant (a unique code is unique within a tenant);
   jobs and reports that work across tenants use `AcrossTenants()` deliberately.
4. Existing rows need a tenant: the migration must fill `TenantId` (ask for the first tenant's id) before the column
   becomes required. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Run `dotnet test`. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
