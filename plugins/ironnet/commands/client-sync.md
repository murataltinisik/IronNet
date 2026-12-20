---
description: Lists the API controllers the IronNet Client does not call yet, and adds screens for them on request
argument-hint: "[controller names; default: all]"
---

Compare the IronNet Client with the API, using the `ironnet` skill (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/client.md`,
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/client-pages.md`).

1. Find the API's controllers (`{Ns}/Controllers`) and the Client (`{Ns}.Client`, in or next to the solution). List each
   controller's routes, and the endpoints the Client's API files call.
2. Report, per controller: no screen at all, or the routes the Client does not call (new actions on a known
   controller). Note routes that need no screen (callbacks, webhooks, health). Do not count Studio's
   "// Synced from" files as hand-written.
3. Change nothing unless the user asks. When they pick controllers (or `$ARGUMENTS` names them), add each with the
   steps of `/ironnet:client-screen`, then run `npm run build` once at the end.
