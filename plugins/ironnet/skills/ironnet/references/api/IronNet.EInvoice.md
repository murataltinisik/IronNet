<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.EInvoice

## Registration

- `IServiceCollection AddIronNetEInvoice(this IServiceCollection services, bool inMemory = false)`: The e-invoice service. Register your integrator as IEInvoiceProvider, or pass `inMemory` for development and tests.

## `IEInvoiceProvider`

An e-invoice integrator (özel entegratör): signs documents with the company's financial seal, delivers them through GİB and reports their state. Each integrator has its own API and contract; implement this interface for yours (an `InMemoryEInvoiceProvider` stands in for development and tests).

- `Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)`: The e-Fatura user with this VKN/TCKN, or null when the buyer is not registered (send e-Arşiv).
- `Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)`
- `Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)`

## `IEInvoiceService`

- `Task<InvoiceProfile> ProfileForAsync(InvoiceParty buyer, bool commercial = false, CancellationToken cancellationToken = default)`: The scenario for `buyer`: e-Fatura (Basic, or Commercial when `commercial`) for registered users, e-Arşiv for everyone else.
- `EInvoiceDocument Prepare(Invoice invoice, string? recipientAlias = null)`: Checks the invoice and writes its XML; throws `InvalidInvoiceException`.
- `Task<EInvoiceSubmission> SendAsync(Invoice invoice, CancellationToken cancellationToken = default)`: Prepares and sends the invoice. Refuses an e-Fatura to a buyer that is not registered and an e-Arşiv invoice to one that is (GİB rejects both).

## `IInvoiceNumberSequence`

Hands out invoice numbers. GİB requires numbers of a series to follow each other without gaps within a year, so take the next number in the same transaction that saves the invoice (e.g. a row per series and year updated with a concurrency token) and never reuse one.

- `Task<string> NextAsync(string series, int year, CancellationToken cancellationToken = default)`
