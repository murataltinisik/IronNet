---
type: llm
---

Passes when: it uses [SingleInstance("…{OrderId}")] on the command (or IDistributedLock), says the lock
needs the Redis cache (AddIronNetRedisCache) to work across the three servers, explains that the second
request gets 409 (LockNotAcquiredException, Exceptions.Lock.Busy) or waits with WaitSeconds, and keeps the
paid-status check in the handler as a second guard. Fails if it uses a static lock / SemaphoreSlim (one
process only) or MemoryCache across servers.
