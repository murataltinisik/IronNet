# Taking a payment: checkout, callback, refund

Card data never reaches the application: the buyer pays on the provider's page (iyzico, PayTR,
Stripe), the provider calls back, the callback is verified and compared with the order **stored on
the server**. API and settings in `references/turkiye.md` → Payments.

```csharp
// Program.cs; keys in .env: IronNet__Services__Payments__Iyzico__ApiKey, …__SecretKey
builder.Services.AddIronNetPayments(builder.Configuration).AddIyzico();
```

## The order

```csharp
public class Order : Entity<Guid>
{
    public string Number { get; set; } = string.Empty;   // letters and digits: providers refuse others
    public Guid UserId { get; set; }
    public Money Total { get; set; }                     // amount and currency together
    public OrderStatus Status { get; set; }              // AwaitingPayment, Paid, Failed, Refunded
    public string? PaymentGateway { get; set; }
    public string? PaymentId { get; set; }               // needed for refunds
    public DateTime? PaidAt { get; set; }
}
// configuration: builder.ComplexProperty(x => x.Total) (Money works as an EF Core complex property)
```

## 1. Start the checkout (the buyer, signed in)

```csharp
[RequirePermission("Orders.Pay")]
public class StartCheckoutCommand : ICommand<StartCheckoutResponse>
{
    public Guid OrderId { get; set; }
}

public class StartCheckoutHandler(IOrderRepository orders, OrderBusinessRules rules, IPaymentGateways payments,
    ICurrentUserService currentUser, IIpService ip, IUserRepository users, IOptions<ShopUrlOptions> urls)
    : IRequestHandler<StartCheckoutCommand, StartCheckoutResponse>
{
    public async Task<StartCheckoutResponse> Handle(StartCheckoutCommand request, CancellationToken cancellationToken)
    {
        Guid userId = Guid.Parse(currentUser.UserId!);
        Order order = await rules.MustBeOwnAwaitingPaymentAsync(request.OrderId, userId, cancellationToken);
        User user = await users.GetByIdAsync(userId, cancellationToken: cancellationToken)
                    ?? throw new UnauthenticatedException();

        // Amount and lines come from the stored order, never from the request.
        CheckoutSession session = await payments.Default.CreateCheckoutAsync(new CheckoutRequest
        {
            OrderId = order.Number,
            Amount = order.Total,
            Buyer = new PaymentBuyer
            {
                Id = user.Id.ToString(), FirstName = user.Name, LastName = user.Surname, Email = user.Email,
                Address = order.BillingAddress, City = order.BillingCity, Ip = ip.GetIpAddress() ?? "127.0.0.1"
            },
            Items = [new PaymentItem { Id = order.Number, Name = order.Number, Price = order.Total, Quantity = 1 }],
            // One gateway here; with several, pick it by name: payments.Get("iyzico").
            ReturnUrl = $"{urls.Value.PublicApiUrl}/api/v1/Payments/iyzico/callback",
            MaxInstallments = 6
        }, cancellationToken);

        order.PaymentGateway = session.Gateway;
        await orders.UpdateAsync(order, cancellationToken);
        return new StartCheckoutResponse { PaymentPageUrl = session.PaymentPageUrl, EmbedHtml = session.EmbedHtml };
    }
}
```

`ReturnUrl` is the API's public address (behind Nginx, the domain, not `localhost`). `ShopUrlOptions`
is the project's own options class (`PublicApiUrl`, `ClientUrl`), registered with
`services.AddIronNetOptions<ShopUrlOptions>(configuration, "Shop:Urls")` so it is validated at startup. The client redirects the buyer to `PaymentPageUrl` or shows `EmbedHtml`.

## 2. The callback (the provider, anonymous)

The controller reads the raw request (Stripe signs the exact bytes) and passes the plain
`PaymentCallback` to a command; nothing about the payment is believed before `CompleteAsync`
verified it.

```csharp
[AllowAnonymousRequest]                 // the provider has no token; the signature is the check
[SkipRateLimit]                         // providers retry from few addresses
[CacheRemove("Orders", true)]
public class CompletePaymentCommand : ICommand<CompletePaymentResponse>
{
    public string Gateway { get; set; } = string.Empty;
    [NoSanitize] public PaymentCallback Callback { get; set; } = new();   // signed raw data: never changed or refused
}

public class CompletePaymentHandler(IPaymentGateways payments, IOrderRepository orders)
    : IRequestHandler<CompletePaymentCommand, CompletePaymentResponse>
{
    public async Task<CompletePaymentResponse> Handle(CompletePaymentCommand request, CancellationToken cancellationToken)
    {
        // Forged or tampered callbacks throw PaymentCallbackException (400).
        PaymentResult result = await payments.Get(request.Gateway).CompleteAsync(request.Callback, cancellationToken);

        Order? order = result.OrderId is null ? null
            : await orders.GetSingleAsync(predicate: x => x.Number == result.OrderId, enableTracking: true, cancellationToken: cancellationToken);
        if (order is null)
            return new CompletePaymentResponse { Acknowledgement = result.Acknowledgement };

        // Callbacks repeat: a paid order stays paid, the second call changes nothing.
        if (result.Succeeded && order.Status != OrderStatus.Paid)
        {
            result.EnsureFor(order.Number, order.Total);     // 409 when the order or amount differs
            order.Status = OrderStatus.Paid;
            order.PaymentId = result.PaymentId;
            order.PaidAt = DateTime.UtcNow;
            await orders.UpdateAsync(order, cancellationToken);
            // queue the receipt mail / e-invoice as a background job here
        }
        else if (result.Status == PaymentStatus.Failed && order.Status == OrderStatus.AwaitingPayment)
        {
            order.Status = OrderStatus.Failed;
            await orders.UpdateAsync(order, cancellationToken);
        }
        // Pending (3-D Secure, fraud review): a later callback settles it. Ignored: another event type.
        return new CompletePaymentResponse { Acknowledgement = result.Acknowledgement, OrderNumber = order.Number, Paid = order.Status == OrderStatus.Paid };
    }
}
```

```csharp
/// <summary>Payment provider callbacks and webhooks. Verified by signature, not by token.</summary>
[HttpPost("{gateway}/callback")]
[AllowAnonymous]
public async Task<IActionResult> Callback([FromRoute] string gateway, CancellationToken cancellationToken = default)
{
    PaymentCallback callback = await PaymentCallback.ReadAsync(Request, cancellationToken);
    var result = await mediator.Send(new CompletePaymentCommand { Gateway = gateway, Callback = callback }, cancellationToken);

    if (result.Acknowledgement is { } ok) return Content(ok);                 // PayTR expects "OK"
    return Redirect($"{urls.Value.ClientUrl}/orders/{result.OrderNumber}?paid={result.Paid}");   // iyzico: the buyer's browser
}
```

PayTR calls a notification URL set in its panel (server to server, must answer `OK`); iyzico sends the
buyer's browser back to `ReturnUrl`; Stripe posts webhooks (`WebhookSecret`). Ask which provider the
user has before writing the redirect part.

## 3. Refund (an administrator)

```csharp
[AuditLog(action: ActionLogType.Update)]
[RequireRole("SUPER_ADMIN")]
[RequirePermission("Orders.Refund")]
[CacheRemove("Orders", true)]
public class RefundOrderCommand : ICommand<RefundOrderResponse>
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
}

// handler
Order order = await rules.MustBePaidAsync(request.OrderId, cancellationToken);
var amount = new Money(request.Amount, order.Total.Currency);
rules.CannotRefundMoreThanPaid(order, amount);
RefundResult refund = await payments.Get(order.PaymentGateway!).RefundAsync(new RefundRequest
{
    PaymentId = order.PaymentId, OrderId = order.Number, Amount = amount, Ip = ip.GetIpAddress() ?? "127.0.0.1"
}, cancellationToken);
if (!refund.Succeeded && !refund.Pending)
    throw new OrderRefundFailedException(localization.Translate("Exceptions.Order.RefundFailed"));
```

## Language keys and permissions

- Framework keys every project needs: `Exceptions.Payment.GatewayError`, `Exceptions.Payment.InvalidCallback`.
- The feature's own: `Exceptions.Order.NotFound`, `Exceptions.Order.NotAwaitingPayment`,
  `Exceptions.Order.RefundFailed`, `Exceptions.Order.RefundTooLarge`.
- Seed `Orders.Pay` (and give it to the role ordinary users have) and `Orders.Refund`.

Test in the provider's sandbox first (iyzico's `BaseUrl` is the sandbox by default; PayTR
`TestMode`). Never log the callback body: it can contain the buyer's details.
