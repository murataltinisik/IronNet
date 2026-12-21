---
description: Writes architecture and onboarding docs for an IronNet solution: projects, features, routes, permissions, settings
argument-hint: "[output folder; default: docs/]"
---

Write documentation for this IronNet solution, using the `ironnet` skill, into `$ARGUMENTS` (default `docs/`).

1. `architecture.md`: the projects and what each holds (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md`), the IronNet packages in
   use with one line each, the request pipeline as this solution configures it, external services.
2. `features.md`: per feature its routes (method, path, permission, cached or not) and main rules, from the
   controllers and requests; and the permission and role table from the seed.
3. `setup.md`: requirements, `.env` keys (names and meaning, from `env.example.txt`; never values), how to run,
   migrate, seed, test, and deploy; the Client's setup when it exists.
4. Write from the code, not from guesses; mark anything unclear. Keep it short and link files by path. Change no code.
