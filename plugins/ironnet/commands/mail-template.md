---
description: Adds an IronNet mail template in every language and the code that queues it
argument-hint: "<TemplateName> [what it says, e.g. OrderShipped]"
---

Add the mail template `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md` (Mail templates).

1. `AddIronNetMailTemplates(configuration)` if it is not registered. Find the template folder (`Templates/Mail/<lang>/`)
   and the languages the solution has.
2. Write `<Name>.html` for **every** language with the `Subject:` line and a body in the style of the existing templates
   and `_layout.html`. Use `{{ Name }}` values (HTML-encoded); `{{{ raw }}}` only for HTML the code builds, never for user
   input. Links are absolute (the Client's public address).
3. Queue it from the command or job that needs it (`QueueAsync(new TemplatedMail { ... })`), after the data it describes
   is saved, with the recipient's language.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
