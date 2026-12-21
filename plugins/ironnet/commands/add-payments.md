---
description: Sets up IronNet.Payments (iyzico, PayTR or Stripe) with checkout, verified callback and refund
argument-hint: "<iyzico|paytr|stripe> [more gateways]"
---

Set up card payments in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/turkiye.md` (Payments) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/payment.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. Write the checkout command, the callback command and controller action (raw request through
   `PaymentCallback.ReadAsync`, `CompleteAsync`, `result.EnsureFor(order.Number, order.Total)`, idempotent paid status)
   and the refund command as in the example, adapted to the solution's order entity (ask which entity holds the amount
   if it is not obvious). The amount always comes from the stored order, never from the request. Seed `Orders.Pay`
   and `Orders.Refund` (or the entity's plural) with fixed ids.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
