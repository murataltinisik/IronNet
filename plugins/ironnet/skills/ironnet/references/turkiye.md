<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Turkey: TCKN/VKN/IBAN, NVİ check, money and TCMB rates, payments, subscriptions and quotas, e-invoices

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

## Plans, subscriptions and quotas

```csharp
builder.Services.AddIronNetBilling<AppDbContext>(builder.Configuration);    // OnModelCreating: modelBuilder.ApplyIronNetBilling();
builder.Services.AddScoped<IUsageCounter, UserCounter>();                    // "Users" = live count of the tenant's users
builder.Services.AddIronNetPayments(builder.Configuration).AddStripe().AddIyzico().AddSubscriptions();

[RequiresPlanFeature("Exports")]                  // 402 without it
public sealed record ExportOrdersQuery : IRequest<FileResult>;

[ConsumesQuota("Invoices")]                       // 402 past the limit; rolled back with a failed command
public sealed record CreateInvoiceCommand(...) : ICommand<Guid>;
```

```json
"Billing": {
  "DefaultPlan": "free", "GraceDays": 3,
  "Plans": {
    "free": { "Limits": { "Invoices": 20, "Users": 2 } },
    "pro":  { "Price": 499, "Currency": "TRY", "Interval": "Month", "TrialDays": 14, "Features": [ "Exports" ],
              "Limits": { "Invoices": -1, "Users": 25 }, "StripePriceId": "price_…", "IyzicoPlanCode": "…" }
  }
}
```

Plans live in configuration (`IronNet:Services:Billing`). A plan's name is the language key `Plans.{code}`
(or `NameKey`). A subscription belongs to the tenant, or to the user when there is no multi-tenancy (`ISubscriptionOwner`).
Owners without one are on `DefaultPlan`. In `Limits`, `-1` is unlimited and a metric that is not listed is not included. Limits count
per month from the subscription's start, also on yearly plans; free owners' counts reset every calendar month. A
metric with an `IUsageCounter` (users, projects) is a live count, not a use per month: `[ConsumesQuota("Users")]`
checks `count + 1 ≤ limit`. A use is one atomic `UPDATE … WHERE Used + n <= limit`, so parallel requests on several instances
cannot both take the last unit. `IQuotas` also gives `UsageAsync` / `UsagesAsync` (for a "3 of 20 invoices"
bar), `TryConsumeAsync` and `ReleaseAsync` (a deleted invoice gives its unit back).

`ISubscriptions` manages the lifecycle:
- `StartAsync(owner, plan)` starts a trial (once per owner) or, with `paid: true` after the first payment, an active period.
- `RenewAsync` adds a paid period that follows the current one, and applies a pending downgrade.
- `ChangePlanAsync(plan, atPeriodEnd)` changes the plan now (upgrade) or at the period end (downgrade).
- `CancelAsync` cancels at the period end, or at once with `immediately`.
- `MarkPastDueAsync` marks a renewal that failed.

An unpaid period stays `PastDue` for `GraceDays`, then the owner falls back to the default plan. A cancelled
subscription keeps its plan until the paid period ends. Reads apply this at once. A background service writes the new
status to the rows and tells `ISubscriptionObserver`s, so you can send "your trial has ended" mails. Exceptions:
`PlanFeatureRequiredException` and `QuotaExceededException` (402, keys `Exceptions.Plan.FeatureRequired` {0} feature
and `Exceptions.Quota.Exceeded` {0} metric, {1} limit). OpenAPI marks such endpoints with 402.

Recurring payments: `SubscriptionPayments.CheckoutAsync("stripe" | "iyzico", plan, buyer, returnUrl)` opens the
gateway's subscription checkout. The gateway keeps the card and charges every period. Your webhook endpoint
(a command) calls `HandleAsync(gateway, await PaymentCallback.ReadAsync(Request))`, which verifies the call and
starts, renews, marks past due or cancels the subscription. Events may arrive in any order or twice.
`CancelAsync` and `ChangePlanAsync` act at the gateway and here.

- **Stripe** (Billing, `StripePriceId`): Checkout in subscription mode; the events are `checkout.session.completed`,
  `invoice.paid`, `invoice.payment_failed` and `customer.subscription.deleted`, signed with the webhook secret. Upgrades are
  prorated.
- **iyzico** (`IyzicoPlanCode`, a pricing plan created in the iyzico panel or API): the subscription checkout form
  posts a token to the return URL. Its webhooks (`subscription.order.success` / `failure`) are not trusted as
  sent: the subscription and its last order are read back from the API with your keys. This is because iyzico's
  signature for subscription events is only enabled per account on request.
- **PayTR** has no subscriptions: charge each period with a one-time checkout and call `RenewAsync` when it is paid.

The iyzico subscription client follows iyzico's official SDKs. Run it once against the sandbox before going
live (`BaseUrl` `https://sandbox-api.iyzipay.com`).

## Cargo (Yurtiçi, Aras, MNG, Sürat)

```csharp
builder.Services.AddIronNetShipping(builder.Configuration)
    .AddYurtici().AddMng();                                   // .AddAras(), .AddSurat(), .AddInMemory() in tests

var cargo = _carriers.Get("yurtici");                          // ICargoProviders; or inject ICargoProvider if only one
var result = await cargo.CreateAsync(new ShipmentRequest
{
    ReferenceKey = order.Code,                                 // your key: unique per shipment, used to track and cancel
    Receiver = new ShipmentReceiver { Name = "Ayşe Yılmaz", Address = "…", City = "İzmir", District = "Konak", Phone = "0532 111 22 33" },
    Pieces = 2, Desi = 3, Kg = 2.5m,
    CashOnDelivery = 150                                       // kapıda ödeme; CashOnDeliveryByCard for card
});
if (!result.Succeeded) throw new SafeException(result.Message!);     // ErrorCode is the carrier's own code

var info = await cargo.TrackAsync(order.Code);                 // null: the carrier does not know the key
// info.Status: Created, Accepted, InTransit, AtDeliveryBranch, OutForDelivery, Delivered, NotDelivered, Returning, Returned, Cancelled…
// info.TrackingNumber exists once the branch takes the parcel in; info.TrackingUrl is the carrier's public page
await cargo.CancelAsync(order.Code);                           // false when the parcel is already on its way
```

```json
"IronNet": { "Services": { "Shipping": {
  "Yurtici": { "Username": "", "Password": "", "UseTest": true },
  "Aras":    { "Username": "", "Password": "", "QueryUsername": "", "QueryPassword": "", "CustomerCode": "", "UseTest": true },
  "Mng":     { "ClientId": "", "ClientSecret": "", "CustomerNumber": "", "Password": "", "UseTest": true },
  "Surat":   { "CustomerCode": "", "Password": "", "WebPassword": "" }
} } }
```

Each carrier's own codes and texts become `ShipmentStatus`, and its movements become `TrackingEvent`s (time,
text, branch). Phone numbers are normalized to the format each carrier wants. Faults and unreachable services
throw `CargoProviderException`; a refused shipment is a result with `Succeeded = false`. MNG's token is cached
and renewed on 401. Track with a background job (shipments change a few times a day) rather than on every page view.

The requests follow each carrier's integration documents and published sample code; they were not tested
against the live services. Try each with your account on its test environment before going live (Yurtiçi's
published test user is `YKTEST` / `YK`, Aras's `neodyum` / `nd2580`). For Sürat the SOAP namespace is the
common `http://tempuri.org/`; if your account's WSDL says otherwise, set `Url` and report it.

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

Signing with the financial seal and delivery go through a special integrator (özel entegratör).
`IronNet.EInvoice.Integrators` has four; for another, implement `IEInvoiceProvider` (`FindRecipientAsync`,
`SendAsync`, `GetStatusAsync`). `InMemoryEInvoiceProvider` stands in for development and tests.

### e-İrsaliye and e-SMM

```csharp
builder.Services.AddIronNetEDespatch();      // + your integrator as IEDespatchProvider (inMemory: true for tests)
builder.Services.AddIronNetESmm();           // + IESmmProvider

await _despatches.SendAsync(new DespatchAdvice
{
    Number = "IRS2026000000001", IssueDate = today, DespatchDate = today, DespatchTime = new(9, 30),
    Supplier = company, Customer = buyer,                       // DeliveryAddress when the goods go elsewhere
    Plate = "34ABC123", Drivers = [new Driver("Mehmet", "Kaya", "10000000146")],   // or Carrier = cargo company
    Lines = [new DespatchLine { Name = "Sunucu kabini", Quantity = 2, UnitPrice = 12500 }]
});

var receipt = new FreelanceReceipt                             // serbest meslek makbuzu
{
    Number = "SMM2026000000001", IssueDate = today, Issuer = me, Client = client,
    Lines = [new FreelanceReceiptLine { Name = "Danışmanlık", Gross = 10_000 }],   // VAT 20 % by default
    VatWithholdingPercent = 50                                  // KDV tevkifatı 5/10, when it applies
};
FreelanceReceiptTotals.Of(receipt);     // Gross 10 000, stopaj 2 000 (20 % from companies, 0 from people), VAT 2 000, net 9 000
await _smm.SendAsync(receipt);
```

`DespatchWriter` writes UBL-TR DespatchAdvice (TEMELIRSALIYE, SEVK) and `DespatchChecks` applies GİB's rules:
a delivery address with district, city and a valid postal code, a driver with plate or a carrier, drivers' TCKN,
the despatch date and time. `IEDespatchService.SendAsync` refuses customers who are not e-İrsaliye users
(they get a printed waybill). `FreelanceReceiptWriter` writes the e-SMM as a UBL Invoice with ProfileID
EARSIVBELGE and type SERBESTMESLEKMAKBUZU: income tax withholding (GV stopajı, 0003) in the tax total, VAT
withholding (9015) in the withholding total, gross calculation. Both documents pass the UBL 2.1 schema; the
integrator signs them. The integrators above send e-Fatura and e-Arşiv only: implement `IEDespatchProvider` /
`IESmmProvider` for your integrator's e-İrsaliye and e-SMM services.

### Integrators (İzibiz, Uyumsoft, eLogo, Sovos)

```csharp
builder.Services.AddIzibizEInvoice(builder.Configuration);     // or AddUyumsoftEInvoice, AddElogoEInvoice, AddSovosEInvoice
```

```json
"IronNet": { "Services": { "EInvoice": {
  "Izibiz":   { "Username": "", "Password": "", "SenderAlias": "urn:mail:defaultgb@…", "UseTest": true },
  "Uyumsoft": { "Username": "", "Password": "", "UseTest": true },
  "Elogo":    { "Username": "", "Password": "", "UseTest": true },
  "Sovos":    { "Username": "", "Password": "", "TaxNumber": "", "SenderAlias": "urn:mail:defaultgb@…", "UseTest": true }
} } }
```

| Integrator | Authentication | e-Fatura | e-Arşiv |
|---|---|---|---|
| İzibiz | `LoginRequest` session (renewed on 10002/10004) | `SendInvoiceRequest` with sender/receiver boxes | `WriteToArchiveExtended` (NORMAL or INTERNET, optional mail) |
| Uyumsoft | WS-Security UsernameToken | `SendInvoice`, UBL inline, scenario eInvoice | the same call, scenario eArchive |
| eLogo | `Login` session (renewed on -2) | `SendDocument` DOCUMENTTYPE=EINVOICE, zipped UBL + MD5 | DOCUMENTTYPE=EARCHIVE |
| Sovos (Foriba) | HTTP Basic | `sendUBL`, zipped UBL | `sendInvoice` on the e-Arşiv service |

The integrator signs and envelopes the document; `SendAsync` answers `Queued`, and `GetStatusAsync` follows
it to `Sent`, `Delivered`, `Accepted` / `Rejected` (TICARIFATURA) or `Failed` (GİB's codes 1000…1300 are mapped
the same way everywhere). A document the integrator refuses (schematron, duplicate number) comes back as
`Failed` with its code and message; an outage or wrong password throws `IntegratorException`.
Poll the status from a background job until it settles.

The requests follow each integrator's WSDL and documents and published sample clients; they were not run
against the live services. Try yours on its test environment first (İzibiz test VKN `4840847211`, eLogo
`pb-demo.elogo.com.tr`, Sovos `*test.fitbulut.com`). Uyumsoft's e-Arşiv status uses the same outbox query
as e-Fatura, and Sovos's e-Arşiv status only tells queued, reported or cancelled.
