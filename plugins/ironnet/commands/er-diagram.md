---
description: Draws an ER diagram (Mermaid) of an IronNet solution's entities and relations
argument-hint: "[entities or feature folder; default: all]"
---

Draw an ER diagram of `$ARGUMENTS` (default: all entities), using the `ironnet` skill.

1. Read the entities, their configurations and the model snapshot (`*ModelSnapshot.cs`, the most accurate source):
   tables, keys, foreign keys, required or optional, one-to-one / one-to-many / many-to-many, unique indexes.
2. Write a Mermaid `erDiagram`: entities with their main fields (key, foreign keys, unique and required fields; leave
   the base fields out unless asked), relations with the right cardinality. Split into several diagrams by feature
   group when there are more than about 20 entities.
3. Put it in the answer, or in `docs/er-diagram.md` when the user asks for a file. Note entities without relations
   and foreign keys without an index. Change no code.
