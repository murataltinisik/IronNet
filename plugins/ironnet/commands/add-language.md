---
description: Adds a new language to an IronNet API and its Client: language files, culture, translated texts
argument-hint: "<language code, e.g. de>"
---

Add the language `$ARGUMENTS` to this IronNet solution, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` (Language keys) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` (localization) first.

1. API: a new `lang/<code>.json` with every key of the default language file, the culture added wherever the solution
   lists its languages (localization options, `Accept-Language` handling; read how the existing languages are set up), and mail templates under `Templates/Mail/<code>/` when the solution has them.
2. Client (when present): the language file with every key, registered in the i18n setup and the language picker.
3. Translate every text as `/ironnet:translate` does: real texts, placeholders kept, product names untranslated.
4. Run the checker: no missing keys in any language. List the texts to review (legal, payment, error texts).
