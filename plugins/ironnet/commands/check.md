---
description: Checks an IronNet solution for mistakes that compile but fail at run time (unseeded permissions, missing language keys, cache leaks, secret filter fields, SaveChanges in handlers)
argument-hint: "[solution folder]"
---

Run the IronNet checker on the solution and report what it finds.

1. The folder is `$ARGUMENTS`; when empty, the folder of the nearest `*.sln` / `*.slnx` above the
   current directory.
2. Run, from any directory (.NET 10 runs a single `.cs` file; the first run compiles it, a few seconds):

   ```bash
   dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<folder>"
   ```

   Exit code 0: no errors (warnings may remain); 1: errors found; 2: the folder is wrong.
3. Report the findings grouped by check, errors first. For each, say in one line why it matters at
   run time (the checker's text says it) and what the fix is. Do not list each missing language key
   one by one when there are many: group them by language file.
4. Do not change files unless the user asks. When they ask, fix them following the skill's
   `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` (new language keys in every `lang/*.json`, new permissions seeded with
   fixed ids, `PerUser = true` on lists that depend on the caller) and run the checker again.

It also checks the IronNet Client when it is in or next to the solution folder (or given with
`--client <folder>` after the solution folder).

Warnings can be deliberate (a log list that is never cleared from the cache expires on its own):
mention them, do not insist.
