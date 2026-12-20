---
description: Adds a GitHub Actions workflow for an IronNet solution: build, tests, the IronNet checker, migration and Client checks
argument-hint: "[extra steps, e.g. docker publish]"
---

Add CI to this IronNet solution, using the `ironnet` skill.

1. Read what exists (`.github/workflows/`), the solution file, test projects, the Client and the .NET version.
2. Write `.github/workflows/ci.yml` on push and pull request: setup .NET 10 with NuGet cache, restore, build in Release
   with warnings for IRN analyzers kept visible, `dotnet test`, the IronNet checker (copy
   `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs` into the repository, e.g. `tools/ironnet-check.cs`, and run it with `dotnet run`), a
   check that the model has no pending changes (`dotnet ef migrations has-pending-model-changes`, with dotnet-ef
   installed as a tool), and for the Client `npm ci` and `npm run build` with the Node version it uses.
3. Services the tests need (database, Redis) as workflow services, with throwaway passwords in the workflow, never
   real secrets. Steps that need real secrets use repository secrets and run only on the default branch.
4. Validate the YAML (`actionlint` if available) and tell the user which repository secrets to add, if any.
