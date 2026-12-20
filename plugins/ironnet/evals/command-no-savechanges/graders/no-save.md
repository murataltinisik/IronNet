---
type: regex
pattern: 'await\s+[\w.]+\.SaveChangesAsync\('
match: not_contains
---

The handler does not save by itself.
