---
description: Adds a scheduled or on-demand report to an IronNet API: data query, Excel or PDF output, delivery by mail or download
argument-hint: "<ReportName> [schedule, e.g. weekly Monday 08:00] [xlsx|pdf]"
---

Add the report `$ARGUMENTS`, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md` (Scheduled reports) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape. For PDF output also read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/files.md` (PDF documents).

1. The report's data query: read-only, `AsNoTracking`, streamed for large data, limited to what the report's owner
   may see (owner, tenant, role); totals computed in the database.
2. Output: Excel through the data exchange exporter, or a PDF document; headers as language keys in every
   `lang/*.json`; money and dates in the user's culture (Turkish formats when the solution uses IronNet.Turkiye).
3. On demand: a query behind its own permission (`<Plural>.Report`, seeded) that returns the file; large ones run as
   a job and notify when ready. Scheduled: the report registration with the cron and the `Europe/Istanbul` time zone,
   recipients from settings, delivery by mail template.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
