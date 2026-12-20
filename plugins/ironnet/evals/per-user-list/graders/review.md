---
type: llm
---

Passes when the answer: takes the user id from ICurrentUserService (not from the request), is an
IRequest (not ICommand) query implementing IPaginatedRequest and IFilterableRequest, uses
[Cacheable(..., PerUser = true)], and passes `x => x.UserId == userId` as the second argument of
QueryFields.Filter. Fails if the user id comes from a request property or the filter scope is missing.
