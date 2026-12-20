using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Billing;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Payments;

/// <summary>What a subscription callback or webhook says happened.</summary>
public enum SubscriptionEventKind
{
    /// <summary>The first payment went through; the subscription exists at the gateway.</summary>
    Started,
    /// <summary>A period was paid.</summary>
    Renewed,
    /// <summary>A renewal could not be charged (the gateway retries on its own schedule).</summary>
    PaymentFailed,
    /// <summary>The subscription ended at the gateway.</summary>
    Cancelled,
    /// <summary>A verified event that changes nothing here.</summary>
    Ignored
}

public sealed record SubscriptionEvent(
    string Gateway,
    SubscriptionEventKind Kind,
    string? ExternalId,
    string? OwnerId = null,
    string? PlanCode = null,
    DateTime? PaidUntil = null);

public sealed class SubscriptionCheckoutRequest
{
    public required string OwnerId { get; init; }
    public required PlanDefinition Plan { get; init; }
    public required PaymentBuyer Buyer { get; init; }
    public required string ReturnUrl { get; init; }
    public string? CancelUrl { get; init; }
    public string Language { get; init; } = "tr";
}

/// <summary>
/// Recurring payments run by the gateway: it keeps the card and charges every period; callbacks and
/// webhooks tell the application (<see cref="SubscriptionPayments"/> turns them into <see cref="ISubscriptions"/> calls).
/// </summary>
public interface ISubscriptionGateway
{
    string Name { get; }

    Task<CheckoutSession> CreateCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>Verifies a callback or webhook; a forged one throws <see cref="PaymentCallbackException"/>.</summary>
    Task<SubscriptionEvent> HandleAsync(PaymentCallback callback, CancellationToken cancellationToken = default);

    Task CancelAsync(string externalId, bool atPeriodEnd = true, CancellationToken cancellationToken = default);

    Task ChangePlanAsync(string externalId, PlanDefinition plan, bool atPeriodEnd = false, CancellationToken cancellationToken = default);
}

/// <summary>
/// Stripe Billing: Checkout in subscription mode with the plan's <see cref="PlanDefinition.StripePriceId"/>.
/// Webhook events: checkout.session.completed, invoice.paid, invoice.payment_failed, customer.subscription.deleted.
/// </summary>
public sealed class StripeSubscriptionGateway(StripeGateway stripe) : ISubscriptionGateway
{
    public string Name => "stripe";

    public async Task<CheckoutSession> CreateCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        string price = request.Plan.StripePriceId
            ?? throw new InvalidOperationException($"Plan \"{request.Plan.Code}\" has no StripePriceId.");
        var answer = await stripe.RequestAsync(HttpMethod.Post, "/v1/checkout/sessions",
        [
            new("mode", "subscription"),
            new("success_url", request.ReturnUrl),
            new("cancel_url", request.CancelUrl ?? request.ReturnUrl),
            new("client_reference_id", request.OwnerId),
            new("customer_email", request.Buyer.Email),
            new("locale", request.Language),
            new("line_items[0][price]", price),
            new("line_items[0][quantity]", "1"),
            new("metadata[owner]", request.OwnerId),
            new("metadata[plan]", request.Plan.Code),
            // Invoices of the subscription carry these, so invoice.paid finds the owner on its own.
            new("subscription_data[metadata][owner]", request.OwnerId),
            new("subscription_data[metadata][plan]", request.Plan.Code)
        ], null, cancellationToken);
        long? expires = Json.Long(answer["expires_at"]);
        return new CheckoutSession
        {
            Gateway = Name,
            OrderId = request.OwnerId,
            Token = Json.Text(answer["id"]) ?? "",
            PaymentPageUrl = Json.Text(answer["url"]) ?? "",
            ExpiresAt = expires is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : null
        };
    }

    public Task<SubscriptionEvent> HandleAsync(PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        stripe.Verify(callback.Header("Stripe-Signature"), callback.Body);
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(callback.Body) as JsonObject;
        }
        catch (JsonException)
        {
            root = null;
        }
        if (root?["data"]?["object"] is not JsonObject obj) return Task.FromResult(new SubscriptionEvent(Name, SubscriptionEventKind.Ignored, null));

        string? type = Json.Text(root["type"]);
        var result = type switch
        {
            "checkout.session.completed" when Json.Text(obj["mode"]) == "subscription" => new SubscriptionEvent(Name, SubscriptionEventKind.Started,
                Json.Text(obj["subscription"]), Json.Text(obj["client_reference_id"]) ?? Json.Text(obj["metadata"]?["owner"]), Json.Text(obj["metadata"]?["plan"])),
            "invoice.paid" => Invoice(obj, SubscriptionEventKind.Renewed),
            "invoice.payment_failed" => Invoice(obj, SubscriptionEventKind.PaymentFailed),
            "customer.subscription.deleted" => new SubscriptionEvent(Name, SubscriptionEventKind.Cancelled, Json.Text(obj["id"]),
                Json.Text(obj["metadata"]?["owner"]), Json.Text(obj["metadata"]?["plan"])),
            _ => new SubscriptionEvent(Name, SubscriptionEventKind.Ignored, null)
        };
        return Task.FromResult(result);
    }

    /// <summary>Invoices name their subscription in "parent.subscription_details" (2025 API) or at the top (older versions).</summary>
    private SubscriptionEvent Invoice(JsonObject invoice, SubscriptionEventKind kind)
    {
        var details = invoice["parent"]?["subscription_details"] ?? invoice["subscription_details"];
        string? subscription = Json.Text(details?["subscription"]) ?? Json.Text(invoice["subscription"]);
        if (subscription is null) return new SubscriptionEvent(Name, SubscriptionEventKind.Ignored, null);
        long? end = invoice["lines"]?["data"] is JsonArray { Count: > 0 } lines ? Json.Long(lines[0]?["period"]?["end"]) : null;
        return new SubscriptionEvent(Name, kind, subscription, Json.Text(details?["metadata"]?["owner"]), Json.Text(details?["metadata"]?["plan"]),
            end is { } e && kind == SubscriptionEventKind.Renewed ? DateTimeOffset.FromUnixTimeSeconds(e).UtcDateTime : null);
    }

    public async Task CancelAsync(string externalId, bool atPeriodEnd = true, CancellationToken cancellationToken = default)
    {
        if (atPeriodEnd)
            await stripe.RequestAsync(HttpMethod.Post, $"/v1/subscriptions/{Uri.EscapeDataString(externalId)}", [new("cancel_at_period_end", "true")], null, cancellationToken);
        else
            await stripe.RequestAsync(HttpMethod.Delete, $"/v1/subscriptions/{Uri.EscapeDataString(externalId)}", null, null, cancellationToken);
    }

    public async Task ChangePlanAsync(string externalId, PlanDefinition plan, bool atPeriodEnd = false, CancellationToken cancellationToken = default)
    {
        string price = plan.StripePriceId ?? throw new InvalidOperationException($"Plan \"{plan.Code}\" has no StripePriceId.");
        string path = $"/v1/subscriptions/{Uri.EscapeDataString(externalId)}";
        var current = await stripe.RequestAsync(HttpMethod.Get, path, null, null, cancellationToken);
        string item = Json.Text(current["items"]?["data"]?[0]?["id"]) ?? throw new PaymentGatewayException("The Stripe subscription has no items.");
        await stripe.RequestAsync(HttpMethod.Post, path,
        [
            new("items[0][id]", item),
            new("items[0][price]", price),
            // Upgrades are charged pro rata now; a change at period end is not prorated.
            new("proration_behavior", atPeriodEnd ? "none" : "always_invoice"),
            new("metadata[plan]", plan.Code)
        ], null, cancellationToken);
    }
}

/// <summary>
/// iyzico subscriptions (abonelik): the checkout form of a pricing plan (<see cref="PlanDefinition.IyzicoPlanCode"/>).
/// The form posts a token to the return URL; webhooks (subscription.order.success / failure) are not trusted as
/// sent: the subscription is read back from the API with the merchant's keys, as for the payment form.
/// </summary>
public sealed class IyzicoSubscriptionGateway(IyzicoGateway iyzico) : ISubscriptionGateway
{
    public string Name => "iyzico";

    public async Task<CheckoutSession> CreateCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        string plan = request.Plan.IyzicoPlanCode ?? throw new InvalidOperationException($"Plan \"{request.Plan.Code}\" has no IyzicoPlanCode.");
        var buyer = request.Buyer;
        JsonObject Address() => new()
        {
            ["contactName"] = $"{buyer.FirstName} {buyer.LastName}",
            ["city"] = buyer.City,
            ["country"] = buyer.Country,
            ["address"] = buyer.Address,
            ["zipCode"] = buyer.ZipCode
        };
        var body = new JsonObject
        {
            ["locale"] = request.Language,
            ["conversationId"] = request.OwnerId,
            ["callbackUrl"] = request.ReturnUrl,
            ["pricingPlanReferenceCode"] = plan,
            ["subscriptionInitialStatus"] = "ACTIVE",
            ["customer"] = new JsonObject
            {
                ["name"] = buyer.FirstName,
                ["surname"] = buyer.LastName,
                ["email"] = buyer.Email,
                ["gsmNumber"] = buyer.Phone,
                ["identityNumber"] = buyer.IdentityNumber ?? "11111111111",
                ["billingAddress"] = Address(),
                ["shippingAddress"] = Address()
            }
        };
        var answer = await iyzico.SendAsync(HttpMethod.Post, "/v2/subscription/checkoutform/initialize", body, cancellationToken);
        string token = Json.Text(answer["token"]) ?? "";
        long? expires = Json.Long(answer["tokenExpireTime"]);
        return new CheckoutSession
        {
            Gateway = Name,
            OrderId = request.OwnerId,
            Token = token,
            PaymentPageUrl = request.ReturnUrl,
            EmbedHtml = Json.Text(answer["checkoutFormContent"]),
            ExpiresAt = expires is { } e ? DateTimeOffset.UtcNow.AddSeconds(e) : null
        };
    }

    public async Task<SubscriptionEvent> HandleAsync(PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        // The checkout form's return: a token to read the result with.
        if (callback.Field("token") is { Length: > 0 } token)
        {
            var result = await iyzico.SendAsync(HttpMethod.Get, $"/v2/subscription/checkoutform/{Uri.EscapeDataString(token)}", null, cancellationToken);
            var data = result["data"];
            string? status = Json.Text(data?["subscriptionStatus"]);
            return new SubscriptionEvent(Name, status == "ACTIVE" ? SubscriptionEventKind.Started : SubscriptionEventKind.Ignored,
                Json.Text(data?["referenceCode"]), Json.Text(result["conversationId"]), null, Millis(data?["endDate"]));
        }

        // A webhook: only its reference is used; the state comes from the API.
        string? reference = null;
        try
        {
            reference = Json.Text((JsonNode.Parse(callback.Body) as JsonObject)?["subscriptionReferenceCode"]);
        }
        catch (JsonException)
        {
        }
        if (reference is null) return new SubscriptionEvent(Name, SubscriptionEventKind.Ignored, null);

        var subscription = await iyzico.SendAsync(HttpMethod.Get, $"/v2/subscription/subscriptions/{Uri.EscapeDataString(reference)}", null, cancellationToken);
        var sub = subscription["data"];
        string? state = Json.Text(sub?["subscriptionStatus"]);
        var lastOrder = sub?["orders"] is JsonArray { Count: > 0 } orders ? orders[^1] : null;
        string? orderStatus = Json.Text(lastOrder?["orderStatus"]);
        var kind = state switch
        {
            "CANCELED" or "EXPIRED" => SubscriptionEventKind.Cancelled,
            "UNPAID" => SubscriptionEventKind.PaymentFailed,
            "ACTIVE" when orderStatus == "SUCCESS" => SubscriptionEventKind.Renewed,
            "ACTIVE" when orderStatus == "FAILED" => SubscriptionEventKind.PaymentFailed,
            _ => SubscriptionEventKind.Ignored
        };
        return new SubscriptionEvent(Name, kind, reference, PaidUntil: kind == SubscriptionEventKind.Renewed ? Millis(lastOrder?["endPeriod"]) : null);
    }

    private static DateTime? Millis(JsonNode? node) => Json.Long(node) is { } ms and > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : null;

    public Task CancelAsync(string externalId, bool atPeriodEnd = true, CancellationToken cancellationToken = default)
        // iyzico cancels at once: no further charge, the paid period is honoured by ISubscriptions.
        => iyzico.SendAsync(HttpMethod.Post, $"/v2/subscription/subscriptions/{Uri.EscapeDataString(externalId)}/cancel", new JsonObject(), cancellationToken);

    public Task ChangePlanAsync(string externalId, PlanDefinition plan, bool atPeriodEnd = false, CancellationToken cancellationToken = default)
        => iyzico.SendAsync(HttpMethod.Post, $"/v2/subscription/subscriptions/{Uri.EscapeDataString(externalId)}/upgrade", new JsonObject
        {
            ["newPricingPlanReferenceCode"] = plan.IyzicoPlanCode ?? throw new InvalidOperationException($"Plan \"{plan.Code}\" has no IyzicoPlanCode."),
            ["upgradePeriod"] = atPeriodEnd ? "NEXT_PERIOD" : "NOW",
            ["useTrial"] = false
        }, cancellationToken);
}

/// <summary>
/// Paid plans through a gateway's subscriptions: starts the checkout, turns callbacks into
/// <see cref="ISubscriptions"/> changes, cancels and changes plans at the gateway and here. Call
/// <see cref="HandleAsync"/> from a command (the webhook endpoint), so the change is saved.
/// </summary>
public sealed class SubscriptionPayments(IServiceProvider services, ISubscriptions subscriptions)
{
    public ISubscriptionGateway Gateway(string name)
        => services.GetKeyedService<ISubscriptionGateway>(name.ToLowerInvariant())
           ?? throw new InvalidOperationException($"No subscription gateway named '{name}'. AddIronNetPayments(...).AddStripe() or .AddIyzico() registers one.");

    public async Task<CheckoutSession> CheckoutAsync(string gateway, string planCode, PaymentBuyer buyer, string returnUrl, string? cancelUrl = null,
        CancellationToken cancellationToken = default)
    {
        var owner = (await subscriptions.CurrentAsync(cancellationToken)).OwnerId;
        if (owner.Length == 0) throw new InvalidOperationException("The request has no subscription owner (tenant or user).");
        return await Gateway(gateway).CreateCheckoutAsync(new SubscriptionCheckoutRequest
        {
            OwnerId = owner, Plan = subscriptions.Plan(planCode), Buyer = buyer, ReturnUrl = returnUrl, CancelUrl = cancelUrl
        }, cancellationToken);
    }

    /// <summary>Verifies the callback and applies it; returns what happened (Ignored for events of no interest).</summary>
    public async Task<SubscriptionEvent> HandleAsync(string gateway, PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        var e = await Gateway(gateway).HandleAsync(callback, cancellationToken);
        if (e.Kind == SubscriptionEventKind.Ignored || e.ExternalId is null) return e;

        string? owner = await subscriptions.FindOwnerAsync(e.Gateway, e.ExternalId, cancellationToken) ?? e.OwnerId;
        if (owner is null) return e with { Kind = SubscriptionEventKind.Ignored };
        var state = await subscriptions.GetAsync(owner, cancellationToken);
        bool known = state.ExternalId == e.ExternalId && !state.IsDefault;

        switch (e.Kind)
        {
            case SubscriptionEventKind.Started:
            case SubscriptionEventKind.Renewed when !known:
                // Events can arrive in any order: the first one seen starts the subscription.
                if (!known) await subscriptions.StartAsync(owner, e.PlanCode ?? state.Plan.Code, paid: true, e.Gateway, e.ExternalId, cancellationToken);
                if (e.PaidUntil is { } until) await subscriptions.RenewAsync(owner, until, cancellationToken);
                break;
            case SubscriptionEventKind.Renewed:
                // Without the paid date, a repeated webhook must not add a second period.
                if (e.PaidUntil is not null || state.PeriodEnd <= DateTime.UtcNow.AddDays(1))
                    await subscriptions.RenewAsync(owner, e.PaidUntil, cancellationToken);
                break;
            case SubscriptionEventKind.PaymentFailed when known:
                await subscriptions.MarkPastDueAsync(owner, cancellationToken);
                break;
            case SubscriptionEventKind.Cancelled when known:
                // The paid period stays usable.
                await subscriptions.CancelAsync(owner, immediately: false, cancellationToken);
                break;
        }
        return e with { OwnerId = owner };
    }

    public async Task CancelAsync(bool immediately = false, CancellationToken cancellationToken = default)
    {
        var state = await subscriptions.CurrentAsync(cancellationToken);
        if (state.Gateway is { } g && state.ExternalId is { } id) await Gateway(g).CancelAsync(id, !immediately, cancellationToken);
        await subscriptions.CancelAsync(state.OwnerId, immediately, cancellationToken);
    }

    /// <summary>Upgrades now (charged pro rata by the gateway) or switches at the period end (downgrades).</summary>
    public async Task ChangePlanAsync(string planCode, bool atPeriodEnd = false, CancellationToken cancellationToken = default)
    {
        var state = await subscriptions.CurrentAsync(cancellationToken);
        var plan = subscriptions.Plan(planCode);
        if (state.Gateway is { } g && state.ExternalId is { } id && !state.IsDefault)
            await Gateway(g).ChangePlanAsync(id, plan, atPeriodEnd, cancellationToken);
        await subscriptions.ChangePlanAsync(state.OwnerId, planCode, atPeriodEnd, cancellationToken);
    }
}
