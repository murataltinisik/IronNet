---
description: Reviews the pending IronNet changes before a commit: build, checker, risky migrations, secrets, permissions, tests
argument-hint: "[base branch or commit; default: the working tree against HEAD]"
---

Review the pending changes of this IronNet solution before they are committed, using the `ironnet` skill.

1. The changes: `git diff` (and untracked files) against `$ARGUMENTS`, or against `HEAD` when empty. Read every changed
   file.
2. Run `dotnet build` (report IRN warnings), the checker (`/ironnet:check`) and `dotnet test` if there are tests.
3. Check the diff against `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pitfalls.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md`:
   - handlers calling `SaveChanges`, queries that write, commands without permissions, lists without `PerUser` that
     depend on the caller, `[CacheRemove]` that does not match the list's `[Cacheable]` prefix;
   - new `Translate` keys missing from a `lang/*.json`, new permissions without seed rows, changed seed ids;
   - migrations with `DropTable`, `DropColumn`, `AlterColumn` or `RenameColumn` (data loss): name them;
   - secrets in tracked files (`.env`, keys in `appsettings*.json`, tokens), personal data in logs;
   - external providers left in test mode or pointing at live without a note.
4. Report errors first, then warnings, each with file:line and the fix, then a short summary for the pull request
   (features, endpoints, entities, migrations with the risky ones marked, permissions, tests). Change nothing and do not
   commit; fix only what the user asks.
