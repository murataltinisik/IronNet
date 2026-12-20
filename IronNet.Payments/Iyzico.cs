using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Interfaces;
using IronNet.Core.Money;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Payments;

/// <summary>Bound from "IronNet:Services:Payments:Iyzico".</summary>
public class IyzicoOptions : IValidatedOptions
{
    public string ApiKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    /// <summary>https://api.iyzipay.com in production, https://sandbox-api.iyzipay.com for tests.</summary>
    public string BaseUrl { get; set; } = "https://sandbox-api.iyzipay.com";

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ApiKey, "ApiKey")
        .Required(SecretKey, "SecretKey")
        .When(!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _), "BaseUrl: must be an absolute URL.");
}

/// <summary>
/// iyzico checkout form: the form (or its payment page) collects the card and
/// runs 3-D Secure, then posts a token to the return URL; the result is read
/// back with that token, server to server. Requests are signed with IYZWSv2.
/// </summary>
public sealed class IyzicoGateway(HttpClient http, IOptions<IyzicoOptions> options, ILocalizationService? localization = null) : IPaymentGateway
{
    public string Name => "iyzico";

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var items = PaymentText.ItemsOf(request);
        var b = request.Buyer;
        var address = new JsonObject
        {
            ["contactName"] = $"{b.FirstName} {b.LastName}",
            ["city"] = b.City,
            ["country"] = b.Country,
            ["address"] = b.Address,
            ["zipCode"] = b.ZipCode
        };
        var body = new JsonObject
        {
            ["locale"] = request.Language,
            ["conversationId"] = request.OrderId,
            ["price"] = Price(request.Amount),
            ["paidPrice"] = Price(request.Amount),
            ["currency"] = request.Amount.Currency == "TRY" ? "TRY" : request.Amount.Currency,
            ["basketId"] = request.OrderId,
            ["paymentGroup"] = "PRODUCT",
            ["callbackUrl"] = request.ReturnUrl,
            ["enabledInstallments"] = new JsonArray(Installments(request.MaxInstallments).Select(i => (JsonNode)i).ToArray()),
            ["buyer"] = new JsonObject
            {
                ["id"] = b.Id,
                ["name"] = b.FirstName,
                ["surname"] = b.LastName,
                ["gsmNumber"] = b.Phone,
                ["email"] = b.Email,
                ["identityNumber"] = b.IdentityNumber ?? "11111111111",
                ["registrationAddress"] = b.Address,
                ["ip"] = b.Ip,
                ["city"] = b.City,
                ["country"] = b.Country,
                ["zipCode"] = b.ZipCode
            },
            ["shippingAddress"] = address.DeepClone(),
            ["billingAddress"] = address,
            ["basketItems"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject
            {
                ["id"] = i.Id,
                ["name"] = i.Name,
                ["category1"] = i.Category,
                ["itemType"] = i.Physical ? "PHYSICAL" : "VIRTUAL",
                // iyzico's basket price is the line total.
                ["price"] = Price(i.LineTotal)
            }).ToArray())
        };

        var answer = await PostAsync("/payment/iyzipos/checkoutform/initialize/auth/ecom", body, cancellationToken);
        long? expires = Json.Long(answer["tokenExpireTime"]);
        return new CheckoutSession
        {
            Gateway = Name,
            OrderId = request.OrderId,
            Token = Json.Text(answer["token"]) ?? throw new PaymentGatewayException("iyzico returned no token."),
            PaymentPageUrl = Json.Text(answer["paymentPageUrl"]) ?? "",
            EmbedHtml = Json.Text(answer["checkoutFormContent"]),
            ExpiresAt = expires is { } seconds ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null
        };
    }

    public async Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken = default)
    {
        // The form post carries only a token; the outcome is asked from iyzico, so nothing in the post can be forged.
        string token = callback.Field("token")
                       ?? throw new PaymentCallbackException(PaymentText.Of(localization, "Exceptions.Payment.InvalidCallback", "The payment callback could not be verified."));

        var answer = await PostAsync("/payment/iyzipos/checkoutform/auth/ecom/detail",
            new JsonObject { ["locale"] = "tr", ["conversationId"] = callback.Field("conversationId"), ["token"] = token },
            cancellationToken, failOnStatus: false);

        string? paymentStatus = Json.Text(answer["paymentStatus"]);
        bool ok = Json.Text(answer["status"]) == "success" && paymentStatus == "SUCCESS"
                  && Json.Long(answer["fraudStatus"]) is null or 1;
        string? currency = Json.Text(answer["currency"]);
        decimal? paid = Json.Decimal(answer["paidPrice"]);

        return new PaymentResult
        {
            Gateway = Name,
            Status = ok ? PaymentStatus.Succeeded
                : Json.Long(answer["fraudStatus"]) == 0 || paymentStatus is "INIT_THREEDS" or "CALLBACK_THREEDS" ? PaymentStatus.Pending
                : PaymentStatus.Failed,
            OrderId = Json.Text(answer["basketId"]) ?? Json.Text(answer["conversationId"]),
            PaymentId = Json.Text(answer["paymentId"]),
            Amount = paid is { } p && currency is { Length: 3 } ? new Money(p, currency) : null,
            FailureCode = Json.Text(answer["errorCode"]),
            FailureMessage = Json.Text(answer["errorMessage"])
        };
    }

    public async Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(request.PaymentId)) throw new ArgumentException("iyzico refunds need the PaymentId.", nameof(request));
        var answer = await PostAsync("/v2/payment/refund", new JsonObject
        {
            ["locale"] = "tr",
            ["conversationId"] = request.OrderId ?? request.PaymentId,
            ["paymentId"] = request.PaymentId,
            ["price"] = Price(request.Amount),
            ["currency"] = request.Amount.Currency,
            ["ip"] = request.Ip
        }, cancellationToken, failOnStatus: false);

        bool ok = Json.Text(answer["status"]) == "success";
        return new RefundResult
        {
            Succeeded = ok,
            RefundId = Json.Text(answer["paymentId"]) ?? request.PaymentId,
            FailureCode = Json.Text(answer["errorCode"]),
            FailureMessage = Json.Text(answer["errorMessage"])
        };
    }

    private Task<JsonObject> PostAsync(string path, JsonObject body, CancellationToken cancellationToken, bool failOnStatus = true)
        => SendAsync(HttpMethod.Post, path, body, cancellationToken, failOnStatus);

    /// <summary>A signed call; GET requests sign the path alone (the query string is not signed).</summary>
    internal async Task<JsonObject> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken, bool failOnStatus = true)
    {
        var o = options.Value;
        string json = body?.ToJsonString() ?? "";
        using var message = new HttpRequestMessage(method, new Uri(new Uri(o.BaseUrl), path))
        {
            Content = body is null ? null : new StringContent(json, Encoding.UTF8, "application/json")
        };
        int query = path.IndexOf('?');
        if (query >= 0) path = path[..query];
        string randomKey = RandomKey();
        message.Headers.TryAddWithoutValidation("Authorization", Authorization(o.ApiKey, o.SecretKey, randomKey, path, json));
        message.Headers.TryAddWithoutValidation("x-iyzi-rnd", randomKey);
        message.Headers.TryAddWithoutValidation("x-iyzi-client-version", "ironnet");

        JsonObject? answer;
        try
        {
            using var response = await http.SendAsync(message, cancellationToken);
            answer = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException(PaymentText.Of(localization, "Exceptions.Payment.GatewayError", "The payment provider could not be reached."));
        }

        if (answer is null) throw new PaymentGatewayException(PaymentText.Of(localization, "Exceptions.Payment.GatewayError", "The payment provider could not be reached."));
        if (failOnStatus && Json.Text(answer["status"]) != "success")
            throw new PaymentGatewayException(
                Json.Text(answer["errorMessage"]) ?? PaymentText.Of(localization, "Exceptions.Payment.GatewayError", "The payment provider could not be reached."),
                Json.Text(answer["errorCode"]));
        return answer;
    }

    /// <summary>
    /// IYZWSv2: HMAC-SHA256 (hex) of randomKey + path + body with the secret key,
    /// sent as base64("apiKey:…&amp;randomKey:…&amp;signature:…").
    /// </summary>
    internal static string Authorization(string apiKey, string secretKey, string randomKey, string path, string body)
    {
        string signature = PaymentText.HmacHex(secretKey, randomKey + path + body);
        string value = $"apiKey:{apiKey}&randomKey:{randomKey}&signature:{signature}";
        return "IYZWSv2 " + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }

    private static string RandomKey()
        => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)
           + RandomNumberGenerator.GetInt32(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture);

    internal static string Price(Money money) => money.Round().Amount.ToString("0.0#", CultureInfo.InvariantCulture);

    private static int[] Installments(int max)
        => new[] { 1, 2, 3, 6, 9, 12 }.Where(i => i <= Math.Max(1, max)).ToArray();
}
