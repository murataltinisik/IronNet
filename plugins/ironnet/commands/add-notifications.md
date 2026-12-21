---
description: Sets up the IronNet notification center with mail, SMS and push channels and a notification sent from a feature
argument-hint: "[sms: netgsm|iletimerkezi|twilio] [push: fcm] [event that notifies, e.g. Order shipped]"
---

Set up notifications for `$ARGUMENTS`, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/messaging.md` (Notifications, SMS and push, Mail templates) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. `AddIronNetNotifications` and its store (`ApplyIronNetNotifications()`, migration), the chosen SMS and push
   providers with their keys in `.env`, and the recipient resolver if the reference needs one.
2. The notification for the named event: queued after the change is saved (domain event or the command's end, never
   before), texts and mail template in every language, the recipient's language and channel preferences respected.
   SMS: Turkish characters and the İYS / sender-id rules the reference mentions.
3. Endpoints for the user's own notifications (list, mark read) if the template does not have them, and the Client's
   bell or list when the Client exists.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
