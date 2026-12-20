---
type: regex
pattern: 'CacheRemove\(\s*"Orders"\s*,\s*true\s*\)'
match: contains
---

The fix is `[CacheRemove("Orders", true)]` on the commands that change orders.
