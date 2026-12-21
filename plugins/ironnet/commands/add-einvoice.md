---
description: Sets up IronNet.EInvoice with an integrator (İzibiz, Uyumsoft, eLogo, Sovos) and invoices from paid orders
argument-hint: "<izibiz|uyumsoft|elogo|sovos> [e-irsaliye] [e-smm]"
---

Set up e-invoices (e-Fatura / e-Arşiv) in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/turkiye.md` (E-invoices) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/e-invoice.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. The integrator registration (`AddIzibizEInvoice`, `AddUyumsoftEInvoice`, `AddElogoEInvoice` or `AddSovosEInvoice`
   with `IronNet:Services:EInvoice:<Integrator>`), the invoice built from the paid order as in the example (gap-free
   numbers, totals checked before sending), sending from a background job, and status polling. e-İrsaliye
   (`AddIronNetEDespatch`) and e-SMM (`AddIronNetESmm`) only when asked; their integrator transport is the project's own
   `IEDespatchProvider` / `IESmmProvider`. The integrator clients were not tested against live services: say so.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
