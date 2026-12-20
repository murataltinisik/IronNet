---
description: Explains an error, stack trace or log line from an IronNet solution and finds the code that caused it
argument-hint: "<paste the error, or a correlation id>"
---

Explain the error `$ARGUMENTS`, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/troubleshooting.md` first.

1. If a correlation id is given, find its lines in the logs the solution writes (ask where they are when unclear).
2. Read the exception type, message and stack trace. Map the top frames inside the solution to files and lines, and
   the IronNet frames to the pipeline behavior or service that threw (`${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/pipeline.md`).
3. Say the cause in one or two sentences, why it happens in this code, and the fix with the exact file and change.
   Separate the user's code from configuration (options validation, missing registration, connection strings) and
   from the environment (database down, provider unreachable).
4. Change files only if the user asks. Never print secrets that appear in the error.
