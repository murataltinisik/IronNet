---
description: Sets up external logins (Google, Microsoft…), passkeys and two-factor authentication in an IronNet API, with the Client screens
argument-hint: "[google] [microsoft] [apple] [passkey] [2fa]"
---

Set up `$ARGUMENTS` (default: ask which) in this IronNet API, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/auth.md` (External logins and passkeys, Two-factor authentication) first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Registration and stores as the reference shows, with their migration. Client ids and secrets go in `.env`
   (placeholders in `env.example.txt`); never in `appsettings*.json` or the answer.
2. Redirect URLs: list the exact callback URLs the user must register at each provider (development and production)
   and the allowed origins; refuse open redirects (return URLs only to the Client's own address).
3. Linking: how an external login joins an existing account (verified e-mail only), and how the user unlinks it.
   2FA: setup, recovery codes, and which roles must use it.
4. Client (when present): the provider buttons on the login page, passkey registration and 2FA setup in the
   profile, texts in every language.
5. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Say how to test it locally (provider test apps, `localhost` callbacks) and what cannot be tested here. Offer the migration (`dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`, or `/ironnet:migration`); run it only if the user agrees.
