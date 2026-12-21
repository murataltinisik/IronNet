---
description: Writes release notes for an IronNet solution from commits, migrations and API changes since a tag or branch
argument-hint: "[base tag or branch; default: the latest tag]"
---

Write release notes since `$ARGUMENTS` (default: the latest tag), using the `ironnet` skill.

1. Read `git log <base>..HEAD`, the diff of controllers and requests (as `/ironnet:api-diff` does), new migrations,
   new permissions in the seed, new `.env` keys and package changes.
2. Group for readers: new features, changes, fixes, breaking API changes (with what clients must do), database
   changes (risky operations marked), new permissions to grant, new settings to fill in before deploying.
3. Write it in the user's language (or as asked), in plain words for users and a short technical list for operators.
   Leave out internal refactors. Change no code; write a file only when asked (`CHANGELOG.md` style).
