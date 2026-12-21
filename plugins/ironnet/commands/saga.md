---
description: Adds an IronNet saga: a multi-step process across services with compensation when a step fails
argument-hint: "<SagaName> [steps, e.g. reserve stock -> charge -> create shipment]"
---

Add the saga `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` (Sagas) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.
Also read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md` (integration events, outbox) when steps cross services.

1. Show the steps with, for each, its action, its compensation, what makes it idempotent, and its timeout. Ask when a
   step cannot be undone (a sent mail, a shipped parcel) and put such steps last.
2. Write the saga as the reference shows: state stored with the saga, each step and compensation idempotent (a retry
   must not charge twice), external calls with timeouts, the start from a command after its own changes.
3. A query that shows a saga's state and history for support, behind its own permission (seeded).
4. A test of the happy path and of a failing middle step (compensations run in reverse) if the solution has tests.
   `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
