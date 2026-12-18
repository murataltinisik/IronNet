using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Money;
using Microsoft.AspNetCore.Http;

namespace IronNet.Payments;

/// <summary>
/// A payment provider used through its hosted payment page: the buyer enters
/// the card on the provider's page (iyzico checkout form, PayTR iFrame, Stripe
/// Checkout), so card numbers never reach the application and PCI scope stays
/// minimal. The flow: <see cref="CreateCheckoutAsync"/> → send the buyer to the
/// page → the provider calls back → <see cref="CompleteAsync"/> verifies it and
/// tells what happened → fulfil the order (idempotently: callbacks repeat).
/// </summary>
public interface IPaymentGateway
{
    /// <summary>"iyzico", "paytr" or "stripe".</summary>
    string Name { get; }

    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies a callback or webhook (signature, or a server-to-server query
    /// for providers that only send a token) and returns the payment's state.
    /// A forged callback throws <see cref="PaymentCallbackException"/>.
    /// </summary>
    Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken = default);

    Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken = default);
}

/// <summary>The gateways registered with AddIronNetPayments, by name.</summary>
public interface IPaymentGateways
{
    /// <summary>The gateway of "IronNet:Services:Payments:Default", or the only one registered.</summary>
    IPaymentGateway Default { get; }

    /// <summary>The gateway named <paramref name="name"/> (case ignored); throws when it is not registered.</summary>
    IPaymentGateway Get(string name);

    IReadOnlyCollection<string> Names { get; }
}

public sealed class CheckoutRequest
{
    /// <summary>
    /// The application's order number: comes back in the callback and refunds
    /// refer to it. Letters and digits only (PayTR refuses anything else).
    /// </summary>
    public required string OrderId { get; init; }

    /// <summary>The amount to charge; must equal the sum of the items' line totals when items are given.</summary>
    public required Money Amount { get; init; }

    public required PaymentBuyer Buyer { get; init; }

    /// <summary>Line items as shown on the payment page. One item named after the order is used when empty.</summary>
    public IReadOnlyList<PaymentItem> Items { get; init; } = [];

    /// <summary>
    /// Where the provider sends the buyer (and for iyzico the result token) when
    /// the payment ends. PayTR's server notification URL is set in its panel.
    /// </summary>
    public required string ReturnUrl { get; init; }

    /// <summary>Where the buyer goes on failure or cancel; <see cref="ReturnUrl"/> when null.</summary>
    public string? CancelUrl { get; init; }

    /// <summary>Highest number of installments offered (1 = single payment). Turkish cards only.</summary>
    public int MaxInstallments { get; init; } = 1;

    /// <summary>"tr" or "en".</summary>
    public string Language { get; init; } = "tr";
}

public sealed class PaymentBuyer
{
    public required string Id { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required string Email { get; init; }
    public string? Phone { get; init; }
    /// <summary>TCKN; iyzico requires one and accepts "11111111111" when the buyer has none.</summary>
    public string? IdentityNumber { get; init; }
    public required string Address { get; init; }
    public required string City { get; init; }
    public string Country { get; init; } = "Turkey";
    public string? ZipCode { get; init; }
    /// <summary>The buyer's IP address (from IIpService); providers use it for fraud checks.</summary>
    public required string Ip { get; init; }
}

public sealed class PaymentItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Category { get; init; } = "General";
    /// <summary>Unit price.</summary>
    public required Money Price { get; init; }
    public int Quantity { get; init; } = 1;
    public bool Physical { get; init; } = true;

    public Money LineTotal => Price * Quantity;
}

/// <summary>What the client needs to show the payment page.</summary>
public sealed class CheckoutSession
{
    public required string Gateway { get; init; }
    public required string OrderId { get; init; }
    /// <summary>The provider's id of this checkout (iyzico token, PayTR token, Stripe session id).</summary>
    public required string Token { get; init; }
    /// <summary>A page to redirect to or to show in an iframe.</summary>
    public required string PaymentPageUrl { get; init; }
    /// <summary>iyzico's checkout form script, for embedding the form instead of redirecting.</summary>
    public string? EmbedHtml { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

public enum PaymentStatus
{
    Succeeded,
    Failed,
    /// <summary>Not final yet (bank transfer, 3-D Secure still running); a later callback settles it.</summary>
    Pending,
    /// <summary>A verified event that is not about a payment's outcome (another Stripe event type).</summary>
    Ignored
}

public sealed class PaymentResult
{
    public required string Gateway { get; init; }
    public required PaymentStatus Status { get; init; }
    /// <summary>The application's order number from the checkout.</summary>
    public string? OrderId { get; init; }
    /// <summary>The provider's payment id (iyzico paymentId, Stripe payment intent); refunds use it.</summary>
    public string? PaymentId { get; init; }
    /// <summary>The amount the provider charged (with installment fees for PayTR), when it says.</summary>
    public Money? Amount { get; init; }
    public string? FailureCode { get; init; }
    public string? FailureMessage { get; init; }
    /// <summary>The body the callback endpoint must answer with ("OK" for PayTR), or null.</summary>
    public string? Acknowledgement { get; init; }

    public bool Succeeded => Status == PaymentStatus.Succeeded;

    /// <summary>
    /// Throws <see cref="PaymentMismatchException"/> unless the result is for
    /// <paramref name="orderId"/> and charged at least <paramref name="amount"/>.
    /// Always compare with the order stored on the server, never with values the
    /// client sent: a tampered checkout could otherwise pay 1 TRY for anything.
    /// </summary>
    public PaymentResult EnsureFor(string orderId, Money amount)
    {
        if (!string.Equals(OrderId, orderId, StringComparison.Ordinal))
            throw new PaymentMismatchException($"The payment is for order '{OrderId}', not '{orderId}'.");
        if (Amount is { } charged && (charged.Currency != amount.Currency || charged.Amount < amount.Round().Amount))
            throw new PaymentMismatchException($"The payment charged {charged}, the order is {amount.Round()}.");
        return this;
    }
}

public sealed class RefundRequest
{
    /// <summary>The payment id from <see cref="PaymentResult.PaymentId"/> (iyzico, Stripe).</summary>
    public string? PaymentId { get; init; }
    /// <summary>The order number (PayTR refunds by order).</summary>
    public string? OrderId { get; init; }
    /// <summary>The amount to give back; partial refunds are allowed.</summary>
    public required Money Amount { get; init; }
    /// <summary>The caller's IP (iyzico wants one).</summary>
    public string Ip { get; init; } = "127.0.0.1";
}

public sealed class RefundResult
{
    public required bool Succeeded { get; init; }
    public string? RefundId { get; init; }
    public bool Pending { get; init; }
    public string? FailureCode { get; init; }
    public string? FailureMessage { get; init; }
}

/// <summary>
/// A callback or webhook as received: the raw body (Stripe signs the exact
/// bytes), the form fields and the headers. Read it with <see cref="ReadAsync"/>.
/// </summary>
public sealed class PaymentCallback
{
    public string Body { get; init; } = "";
    public IReadOnlyDictionary<string, string> Form { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? Field(string name) => Form.TryGetValue(name, out var value) ? value : null;
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

    /// <summary>Reads the request without consuming it for later readers.</summary>
    public static async Task<PaymentCallback> ReadAsync(HttpRequest request, CancellationToken cancellationToken = default)
    {
        request.EnableBuffering();
        using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
        string body = await reader.ReadToEndAsync(cancellationToken);
        request.Body.Position = 0;

        var form = new Dictionary<string, string>(StringComparer.Ordinal);
        if (request.HasFormContentType)
        {
            var fields = await request.ReadFormAsync(cancellationToken);
            foreach (var (key, value) in fields) form[key] = value.ToString();
            request.Body.Position = 0;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.Headers) headers[key] = value.ToString();
        return new PaymentCallback { Body = body, Form = form, Headers = headers };
    }
}

/// <summary>The provider refused the request or could not be reached. Answered with 502.</summary>
public class PaymentGatewayException(string message, string? code = null) : SafeException(message)
{
    public string? Code { get; } = code;
    public override int StatusCode => 502;
}

/// <summary>A callback whose signature or token does not check out. Answered with 400.</summary>
public class PaymentCallbackException(string message) : SafeException(message);

/// <summary>A verified payment is for another order or a smaller amount. Answered with 409.</summary>
public class PaymentMismatchException(string message) : SafeException(message)
{
    public override int StatusCode => 409;
}

internal static class PaymentText
{
    /// <summary>The translated text of <paramref name="key"/>, or <paramref name="fallback"/> without localization or translation.</summary>
    public static string Of(ILocalizationService? localization, string key, string fallback, params object[] args)
    {
        string? text = localization?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? string.Format(fallback, args) : text;
    }

    public static string HmacHex(string key, string message)
        => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(message)));

    public static string HmacBase64(string key, string message)
        => Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(message)));

    public static bool SameText(string? a, string? b)
        => a is not null && b is not null
           && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>The items, or one line for the whole order; their total must be the amount.</summary>
    public static IReadOnlyList<PaymentItem> ItemsOf(CheckoutRequest request)
    {
        if (request.Items.Count == 0)
            return [new PaymentItem { Id = request.OrderId, Name = request.OrderId, Price = request.Amount }];

        var total = Money.Sum(request.Items.Select(i => i.LineTotal.Round()), request.Amount.Currency);
        if (total != request.Amount.Round())
            throw new ArgumentException($"The items add up to {total}, the amount is {request.Amount.Round()}.", nameof(request));
        return request.Items;
    }
}

/// <summary>Lenient reads of provider JSON: numbers sent as strings and the other way round.</summary>
internal static class Json
{
    public static string? Text(System.Text.Json.Nodes.JsonNode? node) => node switch
    {
        System.Text.Json.Nodes.JsonValue v when v.TryGetValue<string>(out var s) => s,
        System.Text.Json.Nodes.JsonValue v => v.ToJsonString(),
        _ => null
    };

    public static decimal? Decimal(System.Text.Json.Nodes.JsonNode? node)
        => node is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<decimal>(out var d) ? d
           : decimal.TryParse(Text(node), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p
           : null;

    public static long? Long(System.Text.Json.Nodes.JsonNode? node)
        => Decimal(node) is { } d ? (long)d : null;
}
