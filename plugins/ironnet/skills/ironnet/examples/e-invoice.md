# Issuing an e-invoice for a paid order

IronNet builds and checks the invoice (UBL-TR 1.2, totals, GİB's rules); signing and delivery go
through the company's special integrator (özel entegratör), which the project implements as
`IEInvoiceProvider`. API in `references/turkiye.md` → E-invoices.

The invoice is issued in a **background job** after the payment: the integrator is a remote API
that can be slow or down, and the job is retried.

## Setup

```csharp
// Program.cs
builder.Services.AddIronNetEInvoice(inMemory: builder.Environment.IsDevelopment());
if (!builder.Environment.IsDevelopment())
    builder.Services.AddHttpClient<IEInvoiceProvider, MyIntegratorClient>();   // the integrator's API
builder.Services.AddScoped<IInvoiceNumberSequence, InvoiceNumberSequence>();
```

Ask the user which integrator they use and read its API before writing `MyIntegratorClient`
(`FindRecipientAsync`, `SendAsync`, `GetStatusAsync`). Never invent its endpoints.

## Numbers without gaps

GİB requires the numbers of a series to follow each other without gaps within a year
(`ABC2026000000001`). IronNet formats them (`InvoiceNumbers.Format / TryParse`); the project keeps
the counter:

```csharp
public class InvoiceCounter : Entity<Guid>, IConcurrencyAware   // one row per series and year
{
    public string Series { get; set; } = string.Empty;
    public int Year { get; set; }
    public long Last { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();   // checked by ApplyIronNetConventions()
}

public class InvoiceNumberSequence(ApplicationDbContext db) : IInvoiceNumberSequence
{
    public async Task<string> NextAsync(string series, int year, CancellationToken cancellationToken = default)
    {
        InvoiceCounter counter = await db.Set<InvoiceCounter>().SingleOrDefaultAsync(x => x.Series == series && x.Year == year, cancellationToken)
                                 ?? db.Set<InvoiceCounter>().Add(new InvoiceCounter { Series = series, Year = year }).Entity;
        counter.Last++;
        // Saved with the invoice row in one SaveChanges: a concurrent issuer fails on the stamp
        // and the job retries, so a number is never used twice nor skipped.
        return InvoiceNumbers.Format(series, year, counter.Last);
    }
}
```

## The job

```csharp
public record IssueOrderInvoice(Guid OrderId) : IBackgroundJob;

public class IssueOrderInvoiceHandler(IOrderRepository orders, IOrderInvoiceRepository invoices, IEInvoiceService einvoices,
    IInvoiceNumberSequence numbers, IUnitOfWork unitOfWork, IOptions<CompanyOptions> company, TimeProvider clock)
    : IBackgroundJobHandler<IssueOrderInvoice>
{
    public async Task ExecuteAsync(IssueOrderInvoice job, CancellationToken cancellationToken)
    {
        Order order = await orders.GetByIdAsync(job.OrderId, cancellationToken: cancellationToken)
                      ?? throw new InvalidOperationException($"Order {job.OrderId} is gone.");

        // Step 1, once: number and UUID (ETTN) are reserved and saved before anything is sent, so a
        // retry sends the same invoice again instead of taking a new number.
        OrderInvoice? record = await invoices.GetSingleAsync(predicate: x => x.OrderId == order.Id, enableTracking: true, cancellationToken: cancellationToken);
        if (record is null)
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            record = new OrderInvoice
            {
                OrderId = order.Id, Uuid = Guid.NewGuid(), IssueDate = today,
                Number = await numbers.NextAsync("IRN", today.Year, cancellationToken)
            };
            await invoices.AddAsync(record, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        if (record.Status is EInvoiceStatus.Queued or EInvoiceStatus.Sent or EInvoiceStatus.Delivered or EInvoiceStatus.Accepted)
            return;                                                     // already sent: a repeated run

        InvoiceParty buyer = order.BuyerTaxNumber.Length == 11
            ? new InvoiceParty { TaxNumber = order.BuyerTaxNumber, FirstName = order.BuyerFirstName, LastName = order.BuyerLastName,
                                 District = order.BillingDistrict, City = order.BillingCity, Email = order.BuyerEmail }
            : new InvoiceParty { TaxNumber = order.BuyerTaxNumber, Name = order.BuyerCompany, TaxOffice = order.BuyerTaxOffice,
                                 District = order.BillingDistrict, City = order.BillingCity, Email = order.BuyerEmail };

        var notes = new List<string>();
        var invoice = new Invoice
        {
            Number = record.Number,
            Uuid = record.Uuid,
            IssueDate = record.IssueDate,
            Profile = await einvoices.ProfileForAsync(buyer, cancellationToken: cancellationToken), // e-Fatura user? else e-Arşiv
            Seller = company.Value.ToParty(),
            Buyer = buyer,
            OrderNumber = order.Number,
            Lines = order.Lines.Select(l => new InvoiceLine
            {
                Name = l.ProductName, Quantity = l.Quantity, UnitPrice = l.UnitPrice.Amount, VatRate = l.VatRate
            }).ToList(),
            Notes = notes,
        };
        // The amount in words ("YALNIZ …", IronNet.Turkiye), from the same per-line rounding GİB checks.
        notes.Add(TurkishNumberWords.InvoiceLine(InvoiceTotals.Of(invoice).Payable));

        // InvalidInvoiceException (400) lists what GİB would refuse: fix the data, do not retry.
        EInvoiceSubmission submission = await einvoices.SendAsync(invoice, cancellationToken);
        record.Status = submission.Status;
        record.Message = submission.Message;
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
```

Queue it from the payment callback once the order is paid:
`await jobs.EnqueueAsync(new IssueOrderInvoice(order.Id), cancellationToken);`

## Status, cancel, returns

- A recurring job asks `IEInvoiceProvider.GetStatusAsync(record.Uuid)` for invoices still `Queued` or
  `Sent` and stores the answer (TICARIFATURA: `Accepted` / `Rejected` within 8 days).
- A refund after the invoice is a return invoice (`Type = InvoiceType.Return`, `ReturnOf = (number,
  date)`), not a change to the original.
- `InvoiceChecks.Validate(invoice)` before saving an order catches a wrong VKN/TCKN or a missing
  exemption code while the user can still fix it.

## Tests

`AddIronNetEInvoice(inMemory: true)` registers `InMemoryEInvoiceProvider`: `Register(taxNumber, title)`
a buyer to test the e-Fatura path, leave it out for e-Arşiv, and assert on `Sent` (each document's
`Invoice`, `Totals` and UBL `Xml`).
