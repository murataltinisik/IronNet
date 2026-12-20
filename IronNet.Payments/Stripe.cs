using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Interfaces;
using IronNet.Core.Money;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Payments;

/// <summary>Bound from "IronNet:Services:Payments:Stripe".</summary>
public class StripeOptions : IValidatedOptions
{
    /// <summary>sk_live_… or sk_test_….</summary>
    public string SecretKey { get; set; } = "";
    /// <summary>The webhook endpoint's signing secret (whsec_…).</summary>
    public string WebhookSecret { get; set; } = "";
    /// <summary>How old a webhook's timestamp may be; older ones are replays.</summary>
    public int WebhookToleranceSeconds { get; set; } = 300;
    public string BaseUrl { get; set; } = "https://api.stripe.com";

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(SecretKey, "SecretKey")
        .Required(WebhookSecret, "WebhookSecret")
        .Between(WebhookToleranceSeconds, 10, 3600, "WebhookToleranceSeconds")
        .When(!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _), "BaseUrl: must be an absolute URL.");
}

/// <summary>
/// Stripe Checkout: a Checkout Session (hosted page), webhooks verified with
/// the Stripe-Signature header (HMAC-SHA256 over "{t}.{raw body}", with a
/// replay window), refunds of the payment intent.
/// </summary>
public sealed class StripeGateway(HttpClient http, IOptions<StripeOptions> options, ILocalizationService? localization = null, TimeProvider? clock = null) : IPaymentGateway
{
    public string Name => "stripe";

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var items = PaymentText.ItemsOf(request);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("success_url", request.ReturnUrl),
            new("cancel_url", request.CancelUrl ?? request.ReturnUrl),
            new("client_reference_id", request.OrderId),
            new("customer_email", request.Buyer.Email),
            new("locale", request.Language),
            new("metadata[order_id]", request.OrderId),
            new("payment_intent_data[metadata][order_id]", request.OrderId)
        };
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            fields.Add(new($"line_items[{i}][quantity]", item.Quantity.ToString(CultureInfo.InvariantCulture)));
            fields.Add(new($"line_items[{i}][price_data][currency]", item.Price.Currency.ToLowerInvariant()));
            fields.Add(new($"line_items[{i}][price_data][unit_amount]", MinorUnits(item.Price)));
            fields.Add(new($"line_items[{i}][price_data][product_data][name]", item.Name));
        }

        // The same order and amount reuse one session instead of opening a second one on a double click.
        var answer = await SendAsync("/v1/checkout/sessions", fields, $"checkout-{request.OrderId}-{MinorUnits(request.Amount)}", cancellationToken);
        long? expires = Json.Long(answer["expires_at"]);
        return new CheckoutSession
        {
            Gateway = Name,
            OrderId = request.OrderId,
            Token = Json.Text(answer["id"]) ?? throw new PaymentGatewayException(Error()),
            PaymentPageUrl = Json.Text(answer["url"]) ?? "",
            ExpiresAt = expires is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : null
        };
    }

    public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        Verify(callback.Header("Stripe-Signature"), callback.Body);

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(callback.Body) as JsonObject;
        }
        catch (JsonException)
        {
            root = null;
        }
        if (root?["data"]?["object"] is not JsonObject session) throw Invalid();

        string? type = Json.Text(root["type"]);
        string? paymentStatus = Json.Text(session["payment_status"]);
        var status = type switch
        {
            "checkout.session.completed" => paymentStatus is "paid" or "no_payment_required" ? PaymentStatus.Succeeded : PaymentStatus.Pending,
            "checkout.session.async_payment_succeeded" => PaymentStatus.Succeeded,
            "checkout.session.async_payment_failed" or "checkout.session.expired" => PaymentStatus.Failed,
            _ => PaymentStatus.Ignored
        };

        string? currency = Json.Text(session["currency"])?.ToUpperInvariant();
        long? total = Json.Long(session["amount_total"]);
        return Task.FromResult(new PaymentResult
        {
            Gateway = Name,
            Status = status,
            OrderId = Json.Text(session["client_reference_id"]) ?? Json.Text(session["metadata"]?["order_id"]),
            PaymentId = Json.Text(session["payment_intent"]),
            Amount = total is { } t && currency is { Length: 3 } ? new Money(t * Currencies.MinorUnit(currency), currency) : null,
            FailureCode = status == PaymentStatus.Failed ? type : null
        });
    }

    public async Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(request.PaymentId)) throw new ArgumentException("Stripe refunds need the payment intent id (PaymentId).", nameof(request));
        JsonObject answer;
        try
        {
            answer = await SendAsync("/v1/refunds",
            [
                new("payment_intent", request.PaymentId),
                new("amount", MinorUnits(request.Amount))
            ], null, cancellationToken);
        }
        catch (PaymentGatewayException e)
        {
            return new RefundResult { Succeeded = false, FailureCode = e.Code, FailureMessage = e.Message };
        }

        string? status = Json.Text(answer["status"]);
        return new RefundResult
        {
            Succeeded = status is "succeeded" or "pending",
            Pending = status == "pending",
            RefundId = Json.Text(answer["id"]),
            FailureCode = status is "failed" or "canceled" ? status : null
        };
    }

    /// <summary>Checks "t=…,v1=…[,v1=…]" against the raw body; throws <see cref="PaymentCallbackException"/>.</summary>
    internal void Verify(string? header, string body)
    {
        var o = options.Value;
        if (string.IsNullOrEmpty(header)) throw Invalid();

        string? timestamp = null;
        var signatures = new List<string>();
        foreach (string part in header.Split(','))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string key = part[..eq].Trim(), value = part[(eq + 1)..].Trim();
            if (key == "t") timestamp = value;
            else if (key == "v1") signatures.Add(value);
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) || signatures.Count == 0) throw Invalid();
        long now = (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
        if (Math.Abs(now - seconds) > o.WebhookToleranceSeconds) throw Invalid();

        string expected = PaymentText.HmacHex(o.WebhookSecret, timestamp + "." + body);
        if (!signatures.Any(s => PaymentText.SameText(s, expected))) throw Invalid();
    }

    private Task<JsonObject> SendAsync(string path, IEnumerable<KeyValuePair<string, string>> fields, string? idempotencyKey, CancellationToken cancellationToken)
        => RequestAsync(HttpMethod.Post, path, fields, idempotencyKey, cancellationToken);

    internal async Task<JsonObject> RequestAsync(HttpMethod method, string path, IEnumerable<KeyValuePair<string, string>>? fields, string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var o = options.Value;
        using var message = new HttpRequestMessage(method, new Uri(new Uri(o.BaseUrl), path))
        {
            Content = fields is null ? null : new FormUrlEncodedContent(fields)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.SecretKey);
        if (idempotencyKey is not null) message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

        JsonObject? answer;
        bool success;
        try
        {
            using var response = await http.SendAsync(message, cancellationToken);
            success = response.IsSuccessStatusCode;
            answer = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException(Error());
        }

        if (answer is null) throw new PaymentGatewayException(Error());
        if (!success || answer["error"] is JsonObject)
            throw new PaymentGatewayException(Json.Text(answer["error"]?["message"]) ?? Error(), Json.Text(answer["error"]?["code"]));
        return answer;
    }

    private string Error() => PaymentText.Of(localization, "Exceptions.Payment.GatewayError", "The payment provider could not be reached.");

    private PaymentCallbackException Invalid()
        => new(PaymentText.Of(localization, "Exceptions.Payment.InvalidCallback", "The payment callback could not be verified."));

    internal static string MinorUnits(Money money)
        => ((long)(money.Round().Amount / Currencies.MinorUnit(money.Currency))).ToString(CultureInfo.InvariantCulture);
}
