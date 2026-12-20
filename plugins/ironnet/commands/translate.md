---
description: Fills every missing language key of an IronNet solution (and its Client) with real translations in each language
argument-hint: "[language codes to fill; default: all languages the solution has]"
---

Complete the translations of this IronNet solution, using the `ironnet` skill
(`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` → Language keys).

1. Run the checker (`/ironnet:check`): it lists `Translate` keys missing from each `lang/*.json` and, for the Client,
   missing texts. Also compare the language files with each other: a key in one file and not in another is missing.
2. For each missing key write a real text in that language, in the tone and terms of the existing texts of the same
   file (read neighbouring keys first). Keep placeholders (`{0}`, `{1}`) in the same order and count, HTML and
   markup unchanged, and product names untranslated. Never fill a key with the key itself or with English in another
   language's file.
3. Keep each file's existing order and formatting; add new keys next to their group.
4. Run the checker again; it must report no missing keys. List the texts the user should review (legal, payment and
   error texts, and languages you are less sure of).
