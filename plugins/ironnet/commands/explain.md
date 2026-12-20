---
description: Explains how an IronNet feature or request works end to end: route, pipeline, handler, rules, data, cache and events
argument-hint: "[feature, request or route; default: the solution as a whole]"
---

Explain `$ARGUMENTS` in this IronNet solution, using the `ironnet` skill, for someone new to the project.

- For a request or route: the controller action, the request and its attributes in pipeline order and what each does
  for this request (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pipeline.md`), the validator, the handler step by step, the rules and their
  exceptions with the language keys the user sees, the tables it reads and writes, the cache keys it uses or clears,
  the events and jobs it starts, and the permission a user needs.
- For a feature: its operations in a table (route, permission, cached or not), then the flow of its main command.
- For the whole solution: the projects and what each holds (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md`), the IronNet packages it
  uses, and the features with their routes.
Point to files with paths, keep code quotes short, and answer in the user's language.
