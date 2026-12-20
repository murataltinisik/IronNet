---
tags: [pipeline, locks]
runs: 2
max_turns: 10
allowed_tools: [Read, Glob, Grep, Skill]
---

Our API runs on three servers. Sometimes the same order is charged twice when the user double-clicks
"Pay". How do I stop that in IronNet? Show the change to ChargeOrderCommand.
