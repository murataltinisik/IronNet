using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Interfaces;
using IronNet.Core.Money;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Payments;

/// <summary>Bound from "IronNet:Services:Payments:PayTR".</summary>
public class PayTROptions : IValidatedOptions
{
    public string MerchantId { get; set; } = "";
    public string MerchantKey { get; set; } = "";
    public string MerchantSalt { get; set; } = "";
    /// <summary>Test mode: no money moves (PayTR's test cards).</summary>
    public bool TestMode { get; set; }
    /// <summary>PayTR explains refused token requests in detail; keep off in production.</summary>
    public bool Debug { get; set; }
    /// <summary>Minutes the payment page stays valid.</summary>
    public int TimeoutMinutes { get; set; } = 30;
    public string BaseUrl { get; set; } = "https://www.paytr.com";

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(MerchantId, "MerchantId")
        .Required(MerchantKey, "MerchantKey")
        .Required(MerchantSalt, "MerchantSalt")
        .Between(TimeoutMinutes, 1, 1440, "TimeoutMinutes")
        .When(!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _), "BaseUrl: must be an absolute URL.");
}

/// <summary>
/// PayTR iFrame API: a token request signed with the merchant key and salt, a
/// payment page at /odeme/guvenli/{token}, and a server notification (the
/// "Bildirim URL" set in the PayTR panel) signed the same way. The notification
/// endpoint must answer "OK" (<see cref="PaymentResult.Acknowledgement"/>),
/// otherwise PayTR keeps sending it.
/// </summary>
public sealed class PayTRGateway(HttpClient http, IOptions<PayTROptions> options, ILocalizationService? localization = null) : IPaymentGateway
{
    public string Name => "paytr";

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        if (request.OrderId.Length == 0 || !request.OrderId.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("PayTR order numbers (merchant_oid) may only contain letters and digits.", nameof(request));

        var items = PaymentText.ItemsOf(request);
        string basket = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonArray(items.Select(i =>
            (JsonNode)new JsonArray(i.Name, Amount(i.Price), i.Quantity)).ToArray()).ToJsonString()));

        string paymentAmount = MinorUnits(request.Amount);
        string currency = Currency(request.Amount.Currency);
        string noInstallment = request.MaxInstallments <= 1 ? "1" : "0";
        string maxInstallment = request.MaxInstallments <= 1 ? "0" : Math.Min(request.MaxInstallments, 12).ToString(CultureInfo.InvariantCulture);
        string testMode = o.TestMode ? "1" : "0";
        var b = request.Buyer;

        string hash = o.MerchantId + b.Ip + request.OrderId + b.Email + paymentAmount + basket + noInstallment + maxInstallment + currency + testMode;
        var fields = new Dictionary<string, string>
        {
            ["merchant_id"] = o.MerchantId,
            ["user_ip"] = b.Ip,
            ["merchant_oid"] = request.OrderId,
            ["email"] = b.Email,
            ["payment_amount"] = paymentAmount,
            ["paytr_token"] = PaymentText.HmacBase64(o.MerchantKey, hash + o.MerchantSalt),
            ["user_basket"] = basket,
            ["debug_on"] = o.Debug ? "1" : "0",
            ["no_installment"] = noInstallment,
            ["max_installment"] = maxInstallment,
            ["user_name"] = $"{b.FirstName} {b.LastName}",
            ["user_address"] = $"{b.Address} {b.City}",
            ["user_phone"] = b.Phone ?? "",
            ["merchant_ok_url"] = request.ReturnUrl,
            ["merchant_fail_url"] = request.CancelUrl ?? request.ReturnUrl,
            ["timeout_limit"] = o.TimeoutMinutes.ToString(CultureInfo.InvariantCulture),
            ["currency"] = currency,
            ["test_mode"] = testMode,
            ["lang"] = request.Language == "en" ? "en" : "tr"
        };

        var answer = await PostAsync("/odeme/api/get-token", fields, cancellationToken);
        if (Json.Text(answer["status"]) != "success")
            throw new PaymentGatewayException(Json.Text(answer["reason"]) ?? Error());

        string token = Json.Text(answer["token"]) ?? throw new PaymentGatewayException(Error());
        return new CheckoutSession
        {
            Gateway = Name,
            OrderId = request.OrderId,
            Token = token,
            PaymentPageUrl = new Uri(new Uri(o.BaseUrl), "/odeme/guvenli/" + token).ToString(),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(o.TimeoutMinutes)
        };
    }

    public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        string? orderId = callback.Field("merchant_oid");
        string? status = callback.Field("status");
        string? total = callback.Field("total_amount");
        string expected = PaymentText.HmacBase64(o.MerchantKey, orderId + o.MerchantSalt + status + total);
        if (orderId is null || status is null || total is null || !PaymentText.SameText(callback.Field("hash"), expected))
            throw new PaymentCallbackException(PaymentText.Of(localization, "Exceptions.Payment.InvalidCallback", "The payment callback could not be verified."));

        string currency = callback.Field("currency") is { Length: > 0 } c ? (c == "TL" ? "TRY" : c) : "TRY";
        Money? amount = long.TryParse(total, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? new Money(minor * Currencies.MinorUnit(currency), currency)
            : null;

        return Task.FromResult(new PaymentResult
        {
            Gateway = Name,
            Status = status == "success" ? PaymentStatus.Succeeded : PaymentStatus.Failed,
            OrderId = orderId,
            // PayTR has no separate payment id; refunds go by order number.
            PaymentId = orderId,
            Amount = amount,
            FailureCode = callback.Field("failed_reason_code"),
            FailureMessage = callback.Field("failed_reason_msg"),
            Acknowledgement = "OK"
        });
    }

    public async Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        string orderId = request.OrderId ?? request.PaymentId
                         ?? throw new ArgumentException("PayTR refunds need the OrderId.", nameof(request));
        string amount = Amount(request.Amount);
        var answer = await PostAsync("/odeme/iade", new Dictionary<string, string>
        {
            ["merchant_id"] = o.MerchantId,
            ["merchant_oid"] = orderId,
            ["return_amount"] = amount,
            ["paytr_token"] = PaymentText.HmacBase64(o.MerchantKey, o.MerchantId + orderId + amount + o.MerchantSalt)
        }, cancellationToken);

        bool ok = Json.Text(answer["status"]) == "success";
        return new RefundResult
        {
            Succeeded = ok,
            RefundId = ok ? orderId : null,
            FailureCode = Json.Text(answer["err_no"]),
            FailureMessage = Json.Text(answer["err_msg"])
        };
    }

    private async Task<JsonObject> PostAsync(string path, Dictionary<string, string> fields, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsync(new Uri(new Uri(options.Value.BaseUrl), path), new FormUrlEncodedContent(fields), cancellationToken);
            return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken) ?? throw new PaymentGatewayException(Error());
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException(Error());
        }
    }

    private string Error() => PaymentText.Of(localization, "Exceptions.Payment.GatewayError", "The payment provider could not be reached.");

    /// <summary>Amount in minor units, as payment_amount wants it (34.56 TRY → "3456").</summary>
    internal static string MinorUnits(Money money)
        => ((long)(money.Round().Amount / Currencies.MinorUnit(money.Currency))).ToString(CultureInfo.InvariantCulture);

    /// <summary>"18.00": basket prices and refund amounts.</summary>
    internal static string Amount(Money money) => money.Round().Amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>PayTR spells the lira "TL".</summary>
    private static string Currency(string currency) => currency == "TRY" ? "TL" : currency;
}
