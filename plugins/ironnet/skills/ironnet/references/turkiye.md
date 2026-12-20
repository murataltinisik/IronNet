<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Turkey: TCKN/VKN/IBAN, money and TCMB rates, payments, e-invoices

## Turkish values

```csharp
public class CreateCustomerValidator : AbstractValidator<CreateCustomerCommand>
{
    public CreateCustomerValidator()
    {
        RuleFor(x => x.IdentityNumber).NotEmpty().Tckn();
        RuleFor(x => x.TaxNumber).TaxNumber();          // VKN or TCKN
        RuleFor(x => x.Iban).Iban();                    // Turkish IBANs; Iban(turkishOnly: false) for any country
        RuleFor(x => x.Phone).TurkishMobile();
        RuleFor(x => x.Plate).LicensePlate();
        RuleFor(x => x.City).Province();
    }
}

TurkishIds.IsValidTckn("10000000146");                       // check digits of the population register
Iban.Format("tr330006100519786457841326");                   // "TR33 0006 1005 1978 6457 8413 26"
Iban.TurkishBankName(iban);                                  // "Garanti BBVA", from the EFT code
Provinces.Find("sanliurfa");                                 // Province(63, "Şanlıurfa")
TurkishNumberWords.InvoiceLine(1234.50m);                    // "YALNIZ BİN İKİ YÜZ OTUZ DÖRT TÜRK LİRASI ELLİ KURUŞ"
```

The checks prove a value is well formed, not that it exists (that needs NVI, GİB or the bank). Empty values
pass, so combine them with `NotEmpty()`. Messages are language keys `Validation.TcknValidator`,
`VknValidator`, `TaxNumberValidator`, `IbanValidator`, `TurkishMobileValidator`, `LicensePlateValidator`
and `ProvinceValidator` (with `UseIronNetValidationLocalization`), in English otherwise.

### Checking a TCKN with NVİ (MERNİS)

```csharp
builder.Services.AddIronNetMernis(builder.Configuration);

var check = await _identity.VerifyAsync(new IdentityQuery(cmd.Tckn, cmd.FirstName, cmd.LastName, cmd.BirthYear));
if (check == IdentityCheck.NotMatched) throw new BusinessException("Exceptions.Identity.NotMatched");
```

`IIdentityVerifier` asks NVİ's public KPS service (`TCKimlikNoDogrula`) whether the number, every first name,
the current surname and the birth year belong together. The answer is only yes or no; nothing about the person
comes back. Names are sent in Turkish upper case (`ışık` → `IŞIK`) with the spaces tidied. A number that fails the
check digits is `InvalidNumber` and is not sent. A timeout, an error page or a SOAP fault is `Unavailable`: decide
yourself whether the user can go on (and retry later) or must wait. The number and names are never logged.
Options `IronNet:Services:Mernis`: `Endpoint`, `TimeoutSeconds` (10). The service is public but slow at
times, so call it where you must prove a real person (KYC, membership, e-Arşiv to people), not on every form.

## Money and exchange rates

```csharp
public class Product : Entity<Guid> { public Money Price { get; set; } }      // IronNet.Core.Money
builder.ComplexProperty(p => p.Price);                                        // Price_Amount, Price_Currency columns

var total = Money.Try(100) + Money.Try(20);         // 120.00 TRY; TRY + USD throws CurrencyMismatchException
var vat = total.Percent(20);                         // rounded to the currency's minor unit
var parts = Money.Try(100).Split(3);                 // 33.34, 33.33, 33.33: the parts always add up

builder.Services.AddIronNetTcmbExchangeRates(builder.Configuration);
var usd = await _rates.ConvertAsync(Money.Try(1000), "USD");                   // IExchangeRates, latest bulletin
var rate = await _rates.GetRateAsync("EUR", "TRY", invoiceDate.AddDays(-1));   // VUK: the previous day's bulletin
```

TCMB publishes on working days at 15:30; a date without a bulletin (weekend, holiday) uses the last one
before it. Past bulletins are cached for good, `today.xml` for `LatestCacheMinutes`. Rates are TRY per unit
(JPY is quoted per 100 and divided), cross rates go through TRY, and the rate type is `ForexBuying` (döviz
alış) unless `IronNet:Services:Tcmb:RateType` says otherwise. A missing rate is `ExchangeRateUnavailableException`
(503). Another source implements `IExchangeRateProvider`.

## Payments (iyzico, PayTR, Stripe)

```csharp
builder.Services.AddIronNetPayments(builder.Configuration).AddIyzico().AddPayTR().AddStripe();

// checkout: send the buyer to session.PaymentPageUrl (or show EmbedHtml / an iframe)
var session = await _payments.Default.CreateCheckoutAsync(new CheckoutRequest
{
    OrderId = order.Number,                      // letters and digits
    Amount = order.Total,                        // Money
    Buyer = new PaymentBuyer { Id = …, FirstName = …, LastName = …, Email = …, Address = …, City = …, Ip = _ip.GetClientIp() },
    Items = order.Lines.Select(l => new PaymentItem { Id = …, Name = …, Price = l.UnitPrice, Quantity = l.Quantity }).ToList(),
    ReturnUrl = "https://api.example.com/payments/iyzico/return",
    MaxInstallments = 6
});

// callback / webhook endpoint ([AllowAnonymous]): verify, compare with the stored order, fulfil once
app.MapPost("/payments/{gateway}/callback", async (string gateway, HttpRequest request, IPaymentGateways payments, ...) =>
{
    var result = await payments.Get(gateway).CompleteAsync(await PaymentCallback.ReadAsync(request));
    var order = await orders.FindAsync(result.OrderId);
    if (result.Succeeded) { result.EnsureFor(order.Number, order.Total); await orders.MarkPaidAsync(order, result.PaymentId); }
    return result.Acknowledgement is { } ok ? Results.Text(ok) : Results.Redirect(...);
});

await gateway.RefundAsync(new RefundRequest { PaymentId = order.PaymentId, OrderId = order.Number, Amount = Money.Try(50) });
```

The card is entered on the provider's page, so card data never reaches the application. Callbacks are
verified before anything is believed: iyzico's token is looked up server to server (IYZWSv2-signed),
PayTR's notification hash and Stripe's `Stripe-Signature` (with a 5-minute replay window) are checked in
constant time; a forged one is `PaymentCallbackException` (400). `EnsureFor` compares the verified order
number and amount with the order stored on the server (409 `PaymentMismatchException`). Callbacks repeat,
so mark orders paid idempotently. PayTR's notification URL is set in its panel and must answer `OK`
(`Acknowledgement`). Provider errors are `PaymentGatewayException` (502). Language keys:
`Exceptions.Payment.GatewayError`, `Exceptions.Payment.InvalidCallback`.

| Section (`IronNet:Services:Payments:…`) | Keys |
|---|---|
| (root) | `Default` (gateway name when several are registered) |
| `Iyzico` | `ApiKey`, `SecretKey`, `BaseUrl` (sandbox by default; `https://api.iyzipay.com` in production) |
| `PayTR` | `MerchantId`, `MerchantKey`, `MerchantSalt`, `TestMode`, `Debug`, `TimeoutMinutes` (30) |
| `Stripe` | `SecretKey`, `WebhookSecret`, `WebhookToleranceSeconds` (300) |

## E-invoices (e-Fatura, e-Arşiv)

```csharp
builder.Services.AddIronNetEInvoice();                                  // + your integrator as IEInvoiceProvider
builder.Services.AddScoped<IEInvoiceProvider, MyIntegratorClient>();     // AddIronNetEInvoice(inMemory: true) in development

var profile = await _einvoices.ProfileForAsync(buyer);                   // e-Fatura user? TEMELFATURA : EARSIVFATURA
var invoice = new Invoice
{
    Number = await _numbers.NextAsync("IRN", 2026),                      // IInvoiceNumberSequence: no gaps within a year
    IssueDate = today, Profile = profile, Seller = company, Buyer = buyer,
    Lines =
    [
        new InvoiceLine { Name = "Yazılım lisansı", Quantity = 2, UnitPrice = 500, DiscountPercent = 10, VatRate = 20 },
        new InvoiceLine { Name = "Temizlik", Quantity = 8, UnitCode = "HUR", UnitPrice = 250, VatRate = 20,
                          Withholding = new Withholding("616", 50) },      // with Type = InvoiceType.Withholding
    ],
    Notes = [TurkishNumberWords.InvoiceLine(total)]                      // IronNet.Turkiye
};
var submission = await _einvoices.SendAsync(invoice);                    // keep invoice.Uuid (ETTN) and the status
```

`InvoiceTotals.Of` calculates each line (quantity × price − discount, VAT and withholding rounded per line)
and sums them, so totals equal the printed lines. `UblWriter.ToXml / ToBytes` writes UBL-TR 1.2 in the UBL
schema's element order: SATIS, IADE (with `ReturnOf`), TEVKIFAT, ISTISNA (0 % with the exemption code),
OZELMATRAH, IHRACKAYITLI; foreign currencies with `PricingExchangeRate` (the TCMB rate of the previous day);
e-Arşiv with its send type. `InvoiceChecks.Validate` reports what GİB would refuse (number format and year,
VKN/TCKN, person or company names, VAT rates, missing exemption codes, withholding without TEVKIFAT, returns
without a reference) and `SendAsync` refuses e-Arşiv to a registered e-Fatura user and e-Fatura to anyone
else (`InvalidInvoiceException`, 400, with `Errors`).

Signing with the financial seal and delivery go through a special integrator: each has its own API, so
implement `IEInvoiceProvider` (`FindRecipientAsync`, `SendAsync`, `GetStatusAsync`) for yours.
`InMemoryEInvoiceProvider` stands in for development and tests.
