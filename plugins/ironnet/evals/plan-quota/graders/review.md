---
type: llm
---

Passes when: CreateInvoiceCommand carries [ConsumesQuota("Invoices")] and ExportInvoicesQuery
[RequiresPlanFeature("Exports")] (or the feature name used in the configuration); the plans are in
IronNet:Services:Billing with "Invoices": 20 on free and -1 (unlimited) on pro, and "Exports" in pro's
Features; AddIronNetBilling<TContext> and ApplyIronNetBilling() are registered. Fails if the handler counts
invoices itself and throws (two parallel requests would both pass), or if SaveChanges is called in a handler.
