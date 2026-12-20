<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Payments

## Registration

- `PaymentBuilder AddIronNetPayments(this IServiceCollection services, IConfiguration? configuration = null)`

## `IPaymentGateway`

A payment provider used through its hosted payment page: the buyer enters the card on the provider's page (iyzico checkout form, PayTR iFrame, Stripe Checkout), so card numbers never reach the application and PCI scope stays minimal. The flow: `CreateCheckoutAsync` → send the buyer to the page → the provider calls back → `CompleteAsync` verifies it and tells what happened → fulfil the order (idempotently: callbacks repeat).

- `string Name { get; }`: "iyzico", "paytr" or "stripe".
- `Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)`
- `Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken = default)`: Verifies a callback or webhook (signature, or a server-to-server query for providers that only send a token) and returns the payment's state. A forged callback throws `PaymentCallbackException`.
- `Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken = default)`

## `IPaymentGateways`

The gateways registered with AddIronNetPayments, by name.

- `IPaymentGateway Default { get; }`: The gateway of "IronNet:Services:Payments:Default", or the only one registered.
- `IPaymentGateway Get(string name)`: The gateway named `name` (case ignored); throws when it is not registered.
- `IReadOnlyCollection<string> Names { get; }`

## `ISubscriptionGateway`

Recurring payments run by the gateway: it keeps the card and charges every period; callbacks and webhooks tell the application (`SubscriptionPayments` turns them into `ISubscriptions` calls).

- `string Name { get; }`
- `Task<CheckoutSession> CreateCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default)`
- `Task<SubscriptionEvent> HandleAsync(PaymentCallback callback, CancellationToken cancellationToken = default)`: Verifies a callback or webhook; a forged one throws `PaymentCallbackException`.
- `Task CancelAsync(string externalId, bool atPeriodEnd = true, CancellationToken cancellationToken = default)`
- `Task ChangePlanAsync(string externalId, PlanDefinition plan, bool atPeriodEnd = false, CancellationToken cancellationToken = default)`
