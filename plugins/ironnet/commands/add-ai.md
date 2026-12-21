---
description: Sets up IronNet.AI (Claude, OpenAI or Ollama) with IAiAssistant and, optionally, semantic search
argument-hint: "<anthropic|openai|ollama> [search]"
---

Set up AI in this IronNet solution for `$ARGUMENTS`, using the `ironnet` skill. Read
`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/ai.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/ai.md` first; they have the registration, the configuration keys and the pitfalls.

1. Add the package reference to the API project (and to `Directory.Packages.props` when the solution uses central
   versions) and register it in `Program.cs` next to the other `AddIronNet…` calls, in the order `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/setup.md` shows.
2. Configuration: the non-secret settings in `appsettings.json` under `IronNet:Services:…`; every key, password or token
   in `.env` (`IronNet__Services__…`) and in `.env.example` and `env.example.txt` with an empty value. Never write real secrets to
   `appsettings.json` or to the repository. Start test-mode settings on (`UseTest`, sandbox URLs) where the provider has them.
3. `AddIronNetAI(builder.Configuration)` with `IronNet:Services:AI` (`Provider`, `Model`; Anthropic defaults to
   `claude-opus-5-5`; a `LightModel` for summaries and classification). The key goes to `.env`
   (`IronNet__Services__AI__ApiKey`). For search ("search" in the arguments, or the user asks): embeddings from OpenAI or
   Ollama (Anthropic has none), `.AddEfVectorStore<TContext>()` and `modelBuilder.ApplyIronNetVectors()`, and index /
   remove calls in the commands that save and delete the records. Cap model calls with `[ConsumesQuota]` or
   `[RateLimit]`, and validate what `ExtractAsync<T>` returns before saving it.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
5. Report what was added, which values the user must fill in `.env`, what needs a migration (offer the command, run it
   only if they agree), and that the provider should be tried on its test environment first.
