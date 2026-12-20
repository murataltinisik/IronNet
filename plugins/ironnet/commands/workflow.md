---
description: Adds an approval workflow (state machine) to an IronNet entity: states, transitions, who may make each move, history
argument-hint: "<Entity> [states and moves, e.g. Expense Draft->Submitted->Approved|Rejected]"
---

Add a workflow to `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md` (Workflows and approvals).
When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Ask for the states and moves if not given, and who may make each move (roles or permissions) and which moves need a
   comment. Show the state machine as a short list before writing.
2. Write the state enum, the trigger enum, the `Workflow<TEntity, TState, TTrigger>` class, `IHasState<TState>` on the
   entity, `AddIronNetWorkflows<TContext>(assembly)` and `ApplyIronNetWorkflows()` if they are not there yet.
3. One command per move (or one command with the trigger), each with its permission, calling `Fire(...)`; no
   `SaveChanges` (the command's transaction saves the state and its history row). The state is never set from the
   request body. Add a history query for the entity.
4. Seed the move permissions with fixed ids, add language keys for states, moves and the workflow exceptions
   (`Exceptions.Workflow.*`) to every `lang/*.json`.
5. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
