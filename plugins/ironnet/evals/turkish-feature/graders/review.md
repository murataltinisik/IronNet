---
type: llm
---

Passes when: the explanation is in Turkish (code in English); commands implement ICommand<T> and
their handlers never call SaveChanges; permissions are named Products.Create/Update/Delete,
Products.List for the list and Products.Read for one record, and each gets a seed row with a fixed
id; write commands carry [CacheRemove("Products", true)] matching the list's [Cacheable] prefix;
new Translate keys are added to both lang/en.json and lang/tr.json. Fails if a handler calls
SaveChanges or a permission has no seed row.
