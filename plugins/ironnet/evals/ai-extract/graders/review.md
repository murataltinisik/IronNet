---
type: llm
---

Passes when: AddIronNetAI(configuration) with IronNet:Services:AI (Provider Anthropic, a Claude model) is
shown; the API key goes to .env / environment / a vault, not appsettings.json; the command calls
IAiAssistant.ExtractAsync<T> with a record type; the result is validated (e.g. TurkishIds.IsValidVkn) and
returned for confirmation rather than saved blindly; the command is limited ([ConsumesQuota], [RateLimit] or a
permission). Fails if it calls the Anthropic HTTP API by hand, parses JSON out of free text itself, or puts the
key in appsettings.json.
