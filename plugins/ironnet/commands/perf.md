---
description: Finds performance problems in an IronNet solution: N+1 queries, missing indexes, tracking, caching and paging
argument-hint: "[feature or solution folder]"
---

Look for performance problems in `$ARGUMENTS` (or the whole solution), using the `ironnet` skill.

Check, with file:line:
1. Queries: loops that query per row (N+1), `Include` chains that load more than the response needs (suggest a
   projection), missing `AsNoTracking` / `enableTracking: false` on reads, `ToList` before `Where`, counting with a
   full load, client-side evaluation warnings.
2. Indexes: fields used in `QueryFields` filters and sorts, foreign keys, unique codes and the tenant id without an index
   in the configurations; suggest `HasIndex` lines.
3. Paging and size: lists without paging, sizes above the default, exports and reports in the request instead of a job,
   long pages that should use cursor paging.
4. Caching: frequent lists and lookups without `[Cacheable]`, `[CacheRemove]` that clears too much (a whole prefix on
   every write), per-user caches that should be shared.
5. External calls in the request path (cargo tracking, AI, mail) that belong in a job; missing timeouts.
If the database is reachable and the user agrees, confirm with the query plans of the slowest queries.
Change nothing; report findings in order of risk, each with file:line and the fix, and fix only what the user then asks.
