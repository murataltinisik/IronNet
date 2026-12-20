---
tags: [pipeline]
runs: 2
max_turns: 12
allowed_tools: [Read, Glob, Grep, Skill]
---

In my IronNet Web API, write the Create command, validator and handler for a `Product` (Name, Price)
in `Business/Features/Products`. Only SUPER_ADMIN users with the `Products.Create` permission may call
it, and the product list cache (keys starting with `Products`) must be cleared. Show the code.
