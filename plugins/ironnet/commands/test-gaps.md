---
description: Finds untested rules, commands and exceptions in an IronNet solution and writes the missing tests on request
argument-hint: "[feature; default: all]"
---

Find test gaps in `$ARGUMENTS` (default: the whole solution), using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/testing-guide.md` first.

1. Map the tests that exist (`IronNetTestHost` tests, rules tests) to features: which commands, queries, rules and
   exceptions they reach.
2. Report per feature, most important first: commands without a test, business rules and exceptions no test triggers,
   permission checks never tested with a user who lacks the permission, per-user and tenant scoping never tested with
   a second user, validators without a failing case.
3. When the user agrees, write the missing tests as `/ironnet:test` does (real pipeline, the template's test project),
   then run `dotnet test` and report the result.
