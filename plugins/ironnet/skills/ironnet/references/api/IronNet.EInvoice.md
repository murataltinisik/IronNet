<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.EInvoice

## Registration

- `IServiceCollection AddIronNetEInvoice(this IServiceCollection services, bool inMemory = false)`: The e-invoice service. Register your integrator as IEInvoiceProvider, or pass `inMemory` for development and tests.
- `IServiceCollection AddIronNetEDespatch(this IServiceCollection services, bool inMemory = false)`: e-İrsaliye. Register your integrator as IEDespatchProvider, or pass `inMemory`.
- `IServiceCollection AddIronNetESmm(this IServiceCollection services, bool inMemory = false)`: e-SMM. Register your integrator as IESmmProvider, or pass `inMemory`.

## `IEDespatchProvider`

The integrator side of e-İrsaliye: user list, sending, status. Implement it for yours.

- `Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)`: The registered e-İrsaliye user with this VKN/TCKN, or null.
- `Task<EInvoiceSubmission> SendAsync(EDespatchDocument document, CancellationToken cancellationToken = default)`
- `Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)`

## `IEDespatchService`

- `EDespatchDocument Prepare(DespatchAdvice despatch, string? recipientAlias = null)`: Checks the waybill and writes its XML; throws `InvalidInvoiceException`.
- `Task<EInvoiceSubmission> SendAsync(DespatchAdvice despatch, CancellationToken cancellationToken = default)`: Sends to a registered e-İrsaliye user. Throws `InvalidInvoiceException` when the customer is not one: then the goods travel with a printed waybill.

## `IEInvoiceProvider`

An e-invoice integrator (özel entegratör): signs documents with the company's financial seal, delivers them through GİB and reports their state. Each integrator has its own API and contract; implement this interface for yours (an `InMemoryEInvoiceProvider` stands in for development and tests).

- `Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)`: The e-Fatura user with this VKN/TCKN, or null when the buyer is not registered (send e-Arşiv).
- `Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)`
- `Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)`

## `IEInvoiceService`

- `Task<InvoiceProfile> ProfileForAsync(InvoiceParty buyer, bool commercial = false, CancellationToken cancellationToken = default)`: The scenario for `buyer`: e-Fatura (Basic, or Commercial when `commercial`) for registered users, e-Arşiv for everyone else.
- `EInvoiceDocument Prepare(Invoice invoice, string? recipientAlias = null)`: Checks the invoice and writes its XML; throws `InvalidInvoiceException`.
- `Task<EInvoiceSubmission> SendAsync(Invoice invoice, CancellationToken cancellationToken = default)`: Prepares and sends the invoice. Refuses an e-Fatura to a buyer that is not registered and an e-Arşiv invoice to one that is (GİB rejects both).

## `IESmmProvider`

The integrator side of e-SMM. Implement it for yours.

- `Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, byte[] xml, CancellationToken cancellationToken = default)`
- `Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)`

## `IESmmService`

- `byte[] Prepare(FreelanceReceipt receipt)`: Checks the receipt and writes its XML; throws `InvalidInvoiceException`.
- `Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, CancellationToken cancellationToken = default)`

## `IInvoiceNumberSequence`

Hands out invoice numbers. GİB requires numbers of a series to follow each other without gaps within a year, so take the next number in the same transaction that saves the invoice (e.g. a row per series and year updated with a concurrency token) and never reuse one.

- `Task<string> NextAsync(string series, int year, CancellationToken cancellationToken = default)`
