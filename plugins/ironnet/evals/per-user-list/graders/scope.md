---
type: regex
pattern: '\.Filter\(\s*request\.Filter\s*,'
match: contains
---

The caller's rows are passed as the scope of the client filter, not ANDed separately.
