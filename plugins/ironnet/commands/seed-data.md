---
description: Writes realistic development data for IronNet entities: Turkish names, valid TCKN, IBAN and phone numbers, related rows
argument-hint: "<Entity ...> [count, default 20]"
---

Write development seed data for `$ARGUMENTS`, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/turkiye.md` (validators) when the entities hold Turkish values.

1. Read the entities, their validators and rules so every row passes them: lengths, unique fields, enums, required
   relations (create parents first, reuse their ids).
2. Values look real but are fake: Turkish names and addresses (real il / ilçe), TCKN, VKN and IBAN that pass the
   checksum but are generated, phone numbers in the `5xx` range, e-mails on `example.com`. Never real people's data.
3. Put it where development seed belongs in this solution (a development-only seeder or the template's `--seed`
   path), never in `HasData` migrations and never in production: guard it by environment.
4. Make it re-runnable (skip when rows exist). `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Say how to run it (`dotnet run -- --seed` when the template has it).
