---
description: Writes tests for an IronNet feature through the real pipeline with IronNetTestHost (permissions, validation, rules, caching)
argument-hint: "<Feature or request name>"
---

Write tests for `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/testing-guide.md` and
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/testing.md` first.

1. If there is no `{Ns}.Tests` project, create it as the guide says (xUnit, `IronNet.Testing`, a reference to the API
   project) and add it to the solution (`dotnet sln add`).
2. Read the feature: its requests, attributes, validators, rules and exceptions. Plan the tests from the guide's
   "What to test in a feature" and list them before writing:
   - without a token → 401; signed in without the permission → 403; with it → success;
   - validation failures → 400 with the field;
   - each rule's exception (not found, duplicate, wrong state) with its language key;
   - lists limited to the caller (`PerUser`) do not show another user's rows;
   - a create / update / delete clears the cached list (`[CacheRemove]`);
   - quotas, single instance and jobs the feature queues (`host.Jobs.Of<T>()`), when it uses them.
3. Use `IronNetTestHost`: `host.User.SignIn(TestUser.NewId(), permissions: [...])`, `host.SendAsync(...)`, the fakes for
   mail, jobs, storage and time. Never call real external services (payments, cargo, AI): use their in-memory providers
   or fakes.
4. Run `dotnet test` and fix the tests (not the feature) until they pass; if a test shows a real bug in the feature,
   report it instead of changing the test to match it.
