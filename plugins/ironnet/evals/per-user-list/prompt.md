---
tags: [data, security]
runs: 2
max_turns: 12
allowed_tools: [Read, Glob, Grep, Skill]
---

My .NET 10 Web API uses IronNet (IronNet.Core, IronNet.Behaviors, IronNet.Data; MediatR features under
`Business/Features/<Plural>/Commands|Queries`). Write the query, handler and attributes for a paginated
"my orders" list: every signed-in user sees only their own `Order` rows (Order has `UserId`), the list
supports `?filter=` and `?sort=`, and it is cached for 30 minutes. Show the code only, no project files to edit.
