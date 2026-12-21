---
description: Plans and builds a whole system from an idea ("an e-commerce site"): asks about the goal and what makes it different, writes a plan for approval, then builds it phase by phase
argument-hint: "<idea, e.g. e-commerce site for handmade jewellery> | continue"
---

Plan and build the system `$ARGUMENTS` on IronNet, using the `ironnet` skill (load it first). Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/blueprints.md` (starting points per kind of system) and
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/template-features.md` (what the Web API template already has: users, roles,
permissions, sessions, audit, logs, backups, API keys). Talk to the user in the language they write in; code, file
names and the plan's identifiers are English.

Nothing is written to the project before the user approves the plan. The work has four stages; say which one you are in.

## 1. Understand (questions)

Find the closest blueprint and ask what it cannot decide for you. Ask in **at most two rounds** of short questions
(use the question tool when there is one, with options and a recommended answer first; otherwise a numbered list with
the default in brackets so the user can answer "1b, 2 default…"):

- **Goal:** what the system is for, who uses it (customers, staff, sellers, admins), and what success looks like in
  the first months.
- **Difference:** what this one does that the usual ones do not (the reason it exists). Turn each answer into a
  concrete feature or rule in the plan; if the user has none yet, suggest two or three that fit the idea and ask.
- **Scope:** what must be in the first release, and what can wait.
- **Business rules** the blueprint lists as open (e.g. for a shop: stock reserved at checkout or at payment,
  guest checkout, returns window, single or multiple sellers).
- **Integrations:** payment provider (iyzico, PayTR, Stripe), cargo (Yurtiçi, Aras, MNG, Sürat), e-invoice, mail/SMS,
  file storage, search, AI. Only those the blueprint marks as likely; the rest are defaults.
- **Surface:** the IronNet Client (admin panel) for staff; a public site or a mobile app is the user's own front end
  calling the API (say so; it is not generated).
- **Administrators and Client:** whether every new permission goes to the existing administrators, and whether the
  Client is synced after each phase. Asked once here; the feature steps use these answers instead of asking again.
- **Languages, currencies, multi-tenant** (one company or many), and the expected scale if it changes the design.

Do not ask what has a sensible default (field lengths, page sizes, the template's roles); state the default in the
plan instead. Do not ask a question the user's message already answers.

## 2. Plan (for approval)

Write the plan in the answer and, when a solution folder exists or is about to be created, to `.ironnet/plan.md`
(the file is the plan's memory: `/ironnet:system continue` resumes from it). Shape:

1. **Summary:** goal, users, the differences and the feature or rule each one became.
2. **Already in the template:** the parts the user gets without new code (login, 2FA, roles, permissions, audit…).
3. **Modules:** per area (catalog, orders, payments…) the entities with their fields (type, required, length,
   unique), enums, relations (1-1, 1-n, n-n), operations beyond CRUD (state moves, approvals, exports, reports, jobs),
   and the rules (limits, uniqueness, who may see whose rows).
4. **Roles and permissions:** new roles, which permissions each gets (`{Plural}.Create`, `{Plural}.List`…), rows a
   user only sees for themselves (`PerUser`).
5. **Packages and settings:** each IronNet package with the reason, and the `.env` keys the user will have to fill.
6. **Client screens** (if the Client is wanted) and what stays for the user's own front end (public API routes,
   anonymous endpoints, CORS).
7. **Phases:** phase 1 is the smallest system that works end to end; each phase is a checklist (`- [ ]`) of
   commands from this plugin (`/ironnet:feature Product …`, `/ironnet:relation Order Customer 1-n`,
   `/ironnet:add-payments iyzico`…), in dependency order (referenced entities first), ending with a migration.
8. **Open points and risks:** what the user still has to decide or provide (provider contracts, test accounts,
   legal texts such as KVKK and distance-selling terms), and what is out of scope.

Then ask for approval. Change the plan as often as the user wants; show only what changed. Build nothing until the
user says yes (an answer to a question is not a yes).

## 3. Build (after approval)

- No solution yet: create it with the steps of `/ironnet:new-project` (the plan's name), Client included if planned.
- Work phase by phase, item by item, with the steps of the command each item names (read that command's file under
  `${CLAUDE_PLUGIN_ROOT}/commands/`). Copy the solution's own style; follow `references/conventions.md`.
- After each phase: `dotnet build` with no IRN warnings, then the checker
  (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`); fix what they report.
  Offer the phase's migration (`dotnet ef migrations add <Phase>`), run it only if the user agrees. Tick the phase's
  items in `.ironnet/plan.md`, report briefly, and ask before starting the next phase.
- If building shows the plan was wrong (a relation that does not work, a package that cannot do it), stop, say so,
  and propose the change to the plan instead of improvising.

## 4. Hand over

What was built per phase, the commands to start the API and the Client, the seeded administrator, which `.env` keys
are still empty, what the plan left for later, and the next phase's first item.

`/ironnet:system continue` (or "devam") reads `.ironnet/plan.md`, says where it stopped, and goes on with the first
unticked item after the user confirms.
