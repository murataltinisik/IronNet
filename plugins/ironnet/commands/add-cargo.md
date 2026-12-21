---
description: Sets up IronNet.Shipping (Yurtiçi, Aras, MNG or Sürat) with a ship command and a tracking job
argument-hint: "<yurtici|aras|mng|surat> [more carriers]"
---

Set up cargo shipping in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/turkiye.md` (Cargo) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/cargo.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. `AddIronNetShipping(configuration).AddYurtici()` (or the carriers given), the ship command with
   `[SingleInstance("ship:{OrderId}")]` and the order's own `ReferenceKey`, a check of `result.Succeeded` (a refused
   shipment is a result, not an exception), the carrier and tracking fields on the order (a migration), and a recurring
   background job that calls `TrackAsync` and saves with `IUnitOfWork.SaveChangesAsync`. Seed `Orders.Ship`.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
