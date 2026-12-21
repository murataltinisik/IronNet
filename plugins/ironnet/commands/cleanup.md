---
description: Finds dead parts of an IronNet solution: unused permissions, language keys, features, endpoints, Client screens, settings
argument-hint: "[solution folder]"
---

Find unused parts of this IronNet solution, using the `ironnet` skill.

Report, with file:line:
1. Permissions seeded but required by no request (and requests whose permission is not seeded, from the checker).
2. Language keys in `lang/*.json` used nowhere in the code (`Translate`, exceptions, validators, enums, mail
   templates); keys used by the IronNet packages themselves are not dead: check the template's notes before listing.
3. Requests, handlers, rules and repositories no controller, job or event handler reaches; entities no feature uses.
4. Client: screens without a route or menu, endpoints no page calls, texts no component uses.
5. Settings in `appsettings*.json` / `env.example.txt` nothing reads.
Change nothing; report findings with file:line, and change only what the user then asks. When the user picks items to delete, remove them (seed rows removed through a migration, offered), then
run the build and the checker.
