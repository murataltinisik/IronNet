---
type: llm
---

Passes when: the answer says the commands that change orders (at least the create command) need [CacheRemove("Orders", true)]
(prefix removal matching the cached key's prefix), and does not recommend flushing Redis or
disabling the cache as the fix. Mentioning PerUser for lists filtered by the current user is a plus.
