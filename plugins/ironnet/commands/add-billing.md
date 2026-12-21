---
description: Sets up plans, subscriptions and quotas (402) with IronNet.Data billing
argument-hint: "[plans, e.g. free:Invoices=20 pro:Invoices=-1,Exports]"
---

Set up plans, subscriptions and quotas in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/turkiye.md` (Plans, subscriptions and quotas) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/plans-quotas.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. `AddIronNetBilling<TContext>(configuration)`, `modelBuilder.ApplyIronNetBilling()` in `OnModelCreating`, the plans
   under `IronNet:Services:Billing` (ask for limits and features if not given), `IUsageCounter`s for live counts
   (users, projects), `[ConsumesQuota]` / `[RequiresPlanFeature]` on the requests the user names, a usage query for the
   Client, and the language keys `Exceptions.Plan.FeatureRequired`, `Exceptions.Quota.Exceeded` and `Plans.{code}` in
   every `lang/*.json`. For recurring payments add `.AddSubscriptions()` to the payments registration.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
