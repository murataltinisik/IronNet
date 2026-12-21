---
description: Adds one command or query to an existing IronNet feature (request, handler, validator, rules, controller action, permission, language keys)
argument-hint: "<Feature> <Operation> [fields or description, e.g. Orders Approve Reason:string]"
---

Add the operation `$ARGUMENTS` to an existing feature of this IronNet solution, using the `ironnet` skill (load it first).

When the operation brings a new permission, ask first, right after the command, the two questions of
`${CLAUDE_PLUGIN_ROOT}/commands/feature.md` (grant it to the existing administrators; run `/ironnet:client-sync` afterwards when a Client
exists), unless the message already answers them.

1. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` (One feature, Attributes on requests, Controllers) and, if the solution came
   from the Web API template, `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/template.md`. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.
2. Find the feature (`{Ns}.Business/Features/<Plural>`) and read it end to end: its commands and queries, rules,
   exceptions, controller and the permission rows of its entity in `AuthorizationSeed.cs`. Copy its style.
3. Decide and state briefly: command (`ICommand<T>`, changes data) or query (`IRequest<T>`, reads only); the response;
   the permission (`<Plural>.<Operation>`, or an existing one when the operation is part of it: a filtered list uses
   `<Plural>.List`); roles; caching (`[Cacheable]` on queries, `[CacheRemove("<Plural>", true)]` on commands that change
   cached data); `PerUser = true` when the result depends on the caller; `[SingleInstance]` when two parallel calls
   must not both run (charging, stock, state changes).
4. Write: the request with its attributes, the validator, the handler (no `SaveChanges`: the command's transaction
   saves), new rules and exceptions in the feature's `Rules` / `Exceptions`, the controller action with XML docs and
   response codes (401/403 when it needs a permission, 404 when it loads one record), language keys in **every**
   `lang/*.json`, and a permission row with a new fixed GUID in `AuthorizationSeed.cs` when the permission is new.
5. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
6. A new permission needs a migration (`HasData`): offer `dotnet ef migrations add Add<Plural><Operation>Permission -p {Ns}.Infrastructure -s {Ns}`;
   run it only if the user agrees, with the administrators' grant step when they said yes (`template.md` → Granting
   new permissions to the administrators). If they said yes to the Client, run the steps of `client-sync.md`; it adds the
   new endpoint to a synced file. Otherwise mention `/ironnet:client-sync` when a Client exists.
