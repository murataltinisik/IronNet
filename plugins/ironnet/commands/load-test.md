---
description: Writes a k6 load test for IronNet endpoints with sign-in, realistic requests and thresholds
argument-hint: "<route or feature> [virtual users] [duration]"
---

Write a k6 load test for `$ARGUMENTS`, using the `ironnet` skill.

1. Read the controller and requests: routes, bodies, paging and filters, the permission needed, rate limits on the
   route (`[RateLimit]`), and the caching on the query.
2. `load-tests/<name>.js`: sign in once per virtual user through the template's auth route with credentials from
   environment variables (never written in the file), refresh on 401, realistic requests (different pages, filters,
   ids from a list call), a ramp-up stage, thresholds for p95 latency and error rate.
3. Say what the numbers mean for this endpoint: rate limits will answer 429 (exclude or raise them only in a test
   environment), cached queries will look faster than real ones, writes create rows (use a throwaway database).
   Never point it at production unless the user says so. Show how to run it (`k6 run -e BASE_URL=... -e EMAIL=...`).
