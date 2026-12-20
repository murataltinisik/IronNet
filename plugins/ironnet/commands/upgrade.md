---
description: Upgrades an IronNet solution to the IronNet version of this plugin: package versions, upgrade steps and new language keys
argument-hint: "[target version; default: the plugin's version]"
---

Upgrade this solution's IronNet, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/upgrade.md` first.

1. Find the current version: the `IronNet*` package versions in the `.csproj` files or `Directory.Packages.props`
   (or the DLLs the solution references). The target is `$ARGUMENTS`, or this plugin's version.
2. Read every version between the two in `upgrade.md`. List the steps that apply to this solution (check each one
   against the code: a step about a behavior the solution does not have is skipped, and say so).
3. Change the package versions, apply the steps, and add every new language key of those versions to **every**
   `lang/*.json` of the solution with a real text in that language (English in `en.json`, Turkish in `tr.json`; for other
   languages translate, and say which texts the user should review).
4. `dotnet build` with no IRN warnings, `dotnet test` if there are tests, and the checker (`/ironnet:check`).
5. Report what changed, what needs the user (a migration, users signing in again, configuration on the server), and
   what was skipped. Do not run migrations against a database without asking.
