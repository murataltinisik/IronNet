---
description: Adds an IronNet feature flag that turns an endpoint or behavior on and off per environment, user or tenant
argument-hint: "<FlagName> [what it guards]"
---

Add the feature flag `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/web.md` (Feature flags) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. `AddIronNetFeatureFlags` if not registered; the flag in configuration with its default for each environment.
2. Guard what was named: a request or controller attribute when a whole endpoint is behind it, a check in the handler
   when only a branch is. When off, the endpoint answers as the reference says (not a 500), with a language key.
3. Say who can change it (configuration, runtime settings) and how to remove the flag later (a task in the answer).
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
