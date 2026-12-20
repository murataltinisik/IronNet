---
tags: [cache]
runs: 2
max_turns: 10
allowed_tools: [Read, Glob, Grep, Skill]
---

In my IronNet API, after I create an order the orders list still returns the old data for a while.
The list query has [Cacheable("Orders-page-{Page}-size-{Size}", 10)]. What is wrong and how do I fix it?
