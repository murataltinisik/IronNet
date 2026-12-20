---
description: Adds an IronNet Client screen (list, form, detail, RTK Query endpoints, route, menu, texts) for an API feature
argument-hint: "<Feature> [operations]"
---

Add a Client screen for `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/client.md` (especially
"Adding a screen for a new API feature") and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/client-pages.md` first.

1. Find the Client (`{Ns}.Client`, in or next to the solution) and the API feature's controller. Read the controller's
   routes, request and response types, and the permissions of each action. If the API is not here, ask for the
   controller or write the screen from the user's description.
2. Read one existing screen of the Client end to end and copy its style.
3. Write: the RTK Query endpoints (the cache tags must be invalidated by the create / update / delete mutations), the
   list page with search, `filter` and `sort` through the API as the Client already does, the create / edit form with
   the API's validation messages, the detail view if there is a GetById, the route, the menu item, and the texts
   (tr and en, and any other language the Client has). Hide buttons and routes by the same permission names the API
   requires (`<Plural>.List`, `.Read`, `.Create`, `.Update`, `.Delete`).
4. Run `npm run build` (and the linter if the Client has one) in the Client folder and fix what fails.
5. Report the new files and anything the API lacks for the screen (a lookup endpoint for a picker, a missing filter
   field).
