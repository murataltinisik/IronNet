---
description: Creates a new IronNet Web API project (and optionally its React admin panel) from the IronNet templates
argument-hint: "<ProjectName> [folder]"
---

Create the IronNet project `$ARGUMENTS` with the `ironnet` skill.

Follow `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/new-project.md` (the `ironnet` skill's guide) step by step: the name must be a valid C# namespace,
the templates come from the IronNet.TestAPI and IronNet.Client repositories, personal values in the
template are cleared, `.env` is made from `env.example.txt` with generated secrets and the user's own
connection strings.

- Ask only what the guide says to ask (database and Redis connection, whether a Client is wanted,
  whether to put the project on GitHub). Never invent connection strings or passwords.
- Do not run `dotnet ef database update` against a database the user did not name.
- Finish with `dotnet build` (no IRN warnings), `/ironnet:check`, and the commands to start the API
  (and the Client) in a short list.
- Creating a GitHub repository is always asked first, and private by default.
