---
description: Adds outgoing signed webhooks, or verification of an incoming webhook, to an IronNet solution
argument-hint: "<out|in> <event or source, e.g. out order.paid | in payments>"
---

Add the webhook `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md` (Webhooks).

- **Outgoing:** `AddIronNetWebhooks(configuration)`; an endpoint entity (URL, secret, events, active) with CRUD behind
  its own permissions if the user's customers register URLs; queue the event after the change is saved
  (`QueueAsync(url, secret, "<event>", payload)`, or from a domain event handler); the payload holds ids and public
  fields only. Deliveries go only to public https addresses; say so if the user expects localhost.
- **Incoming:** an anonymous endpoint with `RequireWebhookSignature("<config key>")` / `[VerifyWebhookSignature]`, the
  secret in `.env`, a command that ignores a repeated `X-Webhook-Id`, and nothing believed before the signature is
  checked. For payment providers use their own callback verification (`/ironnet:add-payments`) instead.

`dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
