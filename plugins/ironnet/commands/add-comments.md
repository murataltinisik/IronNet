---
description: Adds comments with mentions, attachments and an activity feed to an IronNet entity
argument-hint: "<Entity> [attachments] [activity]"
---

Set up comments, attachments and activity in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` (Comments, attachments and activity) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/comments-activity.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. `AddIronNetCollaboration<TContext>(configuration)` and `modelBuilder.ApplyIronNetCollaboration()` **before**
   `ApplyIronNetMultiTenancy` / `ApplyIronNetConventions`; for the entity: add/edit/delete comment commands, a comments
   query, attachment upload/download/delete (when asked; storage must be registered), an activity query; each one
   checks first that the user may see the record (the services do not). Mentions are notified from an
   `INotificationHandler<CommentAdded>`. Seed `<Plural>.Comment`, `<Plural>.Attach` and `Comments.Moderate`.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
