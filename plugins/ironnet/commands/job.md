---
description: Adds an IronNet background job: queued by a command or recurring on a cron schedule, with an idempotent handler
argument-hint: "<JobName> [cron, e.g. \"0 3 * * *\"] [what it does]"
---

Add the background job `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md`
(Background jobs) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/background-job.md`. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. If background jobs are not set up, set them up as the example shows (`AddIronNetBackgroundJobs`,
   `ApplyIronNetBackgroundJobs()`, a migration).
2. The job record carries ids only (the handler reads fresh data). The handler is idempotent: a retry or a second run
   must not send a mail twice or charge twice (check a status or a sent-at field first). Use `TimeProvider`, not
   `DateTime.UtcNow`, and save with `IUnitOfWork.SaveChangesAsync` when it changes data (no command transaction runs).
3. Queued: the command that triggers it calls the job queue after its own changes; when other services must react to
   the committed change, use a domain event and the outbox instead, and say why.
   Recurring: register with `.AddRecurring<T>(id, cron, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"))`.
4. Add a test with `host.Jobs.Of<T>()` and `host.RunDueJobsAsync()` if the solution has tests. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
