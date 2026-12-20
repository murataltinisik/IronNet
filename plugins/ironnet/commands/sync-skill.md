---
description: Updates the IronNet skill's template and Client guides from the latest commits of IronNet.TestAPI and IronNet.Client (for IronNet maintainers)
argument-hint: "[since: commit, tag or date; default: the last sync]"
---

Bring the hand-written parts of the `ironnet` skill up to date with the template repositories.
Run this inside a clone of the IronNet repository; the files to change are under
`plugins/ironnet/skills/ironnet/`.

1. Find the template repositories: sibling folders `../ironnet.testapi` / `../IronNet.TestAPI` and
   `../ironnet.client` / `../IronNet.Client`, or clone them (`gh repo clone murataltinisik/IronNet.TestAPI`,
   `gh repo clone murataltinisik/IronNet.Client`). `git pull` them.
2. The starting point is `$ARGUMENTS`; when empty, the commit recorded in the `<!-- Synced: … -->`
   line at the end of `references/template.md` and `references/client.md`.
   Read `git log --stat <since>..HEAD` and the diffs of each repository.
3. Update only what the changes affect:
   - IronNet.TestAPI → `references/template.md` (routes, roles, services, behaviors, Program.cs
     order, `.env` names, language groups) and `examples/feature.md` when the feature shape changed.
   - IronNet.Client → `references/client.md` (API helpers, layout, permissions, texts, adding a screen).
   - Either → `references/new-project.md` when setup steps, file names or personal values changed.
   Write facts that hold for every project made from the template, not the history of the change.
   Never copy personal values (e-mail addresses, SMTP hosts, passwords) into the skill.
4. Regenerate the tables: `python3 scripts/sync-templates.py <TestAPI folder> <Client folder>`
   (`references/template-features.md`, `references/client-pages.md`).
5. Update the `<!-- Synced: TestAPI <sha>, Client <sha> -->` line in `template.md` and `client.md`.
6. Run `python3 scripts/build-skill.py --check` and `claude plugin validate plugins/ironnet`.
7. Show the user a short summary of what changed in the skill. Commit only if they ask.
