---
type: llm
---

Passes when: the answer is in Turkish (code in English); AddIronNetShipping(...).AddYurtici() with the account in
.env and UseTest first; the command calls CreateAsync with the order's own ReferenceKey and checks
result.Succeeded (a refused shipment is a result, not an exception); double submission is prevented
([SingleInstance] or a status check); tracking runs in a recurring background job with TrackAsync and maps
ShipmentStatus.Delivered to the order, not on every page view. Fails if a handler calls SaveChanges, or if
tracking is done in a query on each request.
