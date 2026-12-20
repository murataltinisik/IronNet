---
type: llm
---

Passes when the command has [RequireRole("SUPER_ADMIN")] (other roles may be added),
[RequirePermission("Products.Create")] and [CacheRemove("Products", true)], the validator messages come
from ILocalizationService.Translate keys, the handler adds the entity through a repository without
calling SaveChanges, and the answer says the new permission needs a seed row (AuthorizationSeed) and
the new keys go into every lang/*.json file.
