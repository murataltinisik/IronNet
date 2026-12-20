---
type: llm
---

Passes when: the callback is read with PaymentCallback.ReadAsync and verified with CompleteAsync before
anything is believed; the order is loaded from the database by the result's OrderId and checked with
result.EnsureFor(order.Number, order.Total); marking paid is idempotent (an already paid order is not
changed again); the request is anonymous for the provider ([AllowAnonymous] / [AllowAnonymousRequest])
without reading the current user. Fails if the amount or order id is taken from the client.
