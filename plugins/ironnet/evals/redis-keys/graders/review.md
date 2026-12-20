---
type: llm
---

Passes when: the answer is in Turkish; it explains that ironnet:user-sessions holds the user's
sessions/devices and RefreshToken:{hash} the refresh tokens; it advises against FLUSHDB in
production because it signs everyone out (sessions, refresh tokens, rate limits are lost) and
suggests deleting the feature's cache keys by pattern ({Plural}-*) or fixing the [CacheRemove]
prefix instead.
