using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using IronNet.Core.Money;
using IronNet.Payments;
using IronNet.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class PaymentTests
{
    private sealed class FakeProvider(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public readonly List<(HttpRequestMessage Request, string Body)> Calls = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            var (status, json) = answer(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static CheckoutRequest Order(string id = "ORD1001") => new()
    {
        OrderId = id,
        Amount = Money.Try(120),
        Buyer = new PaymentBuyer
        {
            Id = "42", FirstName = "Ayşe", LastName = "Yılmaz", Email = "ayse@example.com", Phone = "+905321234567",
            IdentityNumber = "10000000146", Address = "Atatürk Cad. 1", City = "İstanbul", Ip = "85.34.78.112"
        },
        Items =
        [
            new PaymentItem { Id = "P1", Name = "Kalem", Price = Money.Try(10), Quantity = 2 },
            new PaymentItem { Id = "P2", Name = "Defter", Price = Money.Try(100), Physical = false }
        ],
        ReturnUrl = "https://shop.example.com/payments/return",
        MaxInstallments = 3
    };

    private static Dictionary<string, string> Form(string body)
        => body.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));

    // ---- iyzico ----

    private static (IyzicoGateway, FakeProvider) Iyzico(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer)
    {
        var fake = new FakeProvider(answer);
        var gateway = new IyzicoGateway(new HttpClient(fake), Options.Create(new IyzicoOptions { ApiKey = "api-key", SecretKey = "secret-key" }));
        return (gateway, fake);
    }

    [Fact]
    public async Task Iyzico_checkout_is_signed_with_IYZWSv2()
    {
        var (gateway, fake) = Iyzico((_, _) => (HttpStatusCode.OK,
            """{"status":"success","token":"tok-1","checkoutFormContent":"<script>…</script>","tokenExpireTime":1800,"paymentPageUrl":"https://sandbox-cpp.iyzipay.com?token=tok-1"}"""));

        var session = await gateway.CreateCheckoutAsync(Order());
        Assert.Equal("tok-1", session.Token);
        Assert.Equal("https://sandbox-cpp.iyzipay.com?token=tok-1", session.PaymentPageUrl);
        Assert.NotNull(session.EmbedHtml);

        var (request, body) = Assert.Single(fake.Calls);
        Assert.Equal("https://sandbox-api.iyzipay.com/payment/iyzipos/checkoutform/initialize/auth/ecom", request.RequestUri!.ToString());

        // Recompute the signature from the documented formula.
        string auth = request.Headers.GetValues("Authorization").Single();
        Assert.StartsWith("IYZWSv2 ", auth);
        var parts = Encoding.UTF8.GetString(Convert.FromBase64String(auth["IYZWSv2 ".Length..])).Split('&')
            .ToDictionary(p => p[..p.IndexOf(':')], p => p[(p.IndexOf(':') + 1)..]);
        Assert.Equal("api-key", parts["apiKey"]);
        Assert.Equal(request.Headers.GetValues("x-iyzi-rnd").Single(), parts["randomKey"]);
        string expected = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes("secret-key"),
            Encoding.UTF8.GetBytes(parts["randomKey"] + "/payment/iyzipos/checkoutform/initialize/auth/ecom" + body)));
        Assert.Equal(expected, parts["signature"]);

        var json = JsonNode.Parse(body)!;
        Assert.Equal("120.0", json["price"]!.GetValue<string>());
        Assert.Equal("ORD1001", json["basketId"]!.GetValue<string>());
        Assert.Equal("20.0", json["basketItems"]![0]!["price"]!.GetValue<string>());   // line total
        Assert.Equal("VIRTUAL", json["basketItems"]![1]!["itemType"]!.GetValue<string>());
        Assert.Equal("[1,2,3]", json["enabledInstallments"]!.ToJsonString());
        Assert.Equal("10000000146", json["buyer"]!["identityNumber"]!.GetValue<string>());
    }

    [Fact]
    public async Task Iyzico_result_is_asked_with_the_token()
    {
        var (gateway, fake) = Iyzico((_, body) => body.Contains("tok-ok")
            ? (HttpStatusCode.OK, """{"status":"success","paymentStatus":"SUCCESS","fraudStatus":1,"paymentId":"2345","paidPrice":120.0,"currency":"TRY","basketId":"ORD1001"}""")
            : body.Contains("tok-review")
                ? (HttpStatusCode.OK, """{"status":"success","paymentStatus":"SUCCESS","fraudStatus":0,"paymentId":"2346","paidPrice":"120.0","currency":"TRY","basketId":"ORD1002"}""")
                : (HttpStatusCode.OK, """{"status":"failure","paymentStatus":"FAILURE","errorCode":"10051","errorMessage":"Kart limiti yetersiz","basketId":"ORD1003"}"""));

        var ok = await gateway.CompleteAsync(new PaymentCallback { Form = new Dictionary<string, string> { ["token"] = "tok-ok" } });
        Assert.True(ok.Succeeded);
        Assert.Equal("2345", ok.PaymentId);
        Assert.Equal(Money.Try(120), ok.Amount);
        ok.EnsureFor("ORD1001", Money.Try(120));
        Assert.Throws<PaymentMismatchException>(() => ok.EnsureFor("ORD1001", Money.Try(150)));
        Assert.Throws<PaymentMismatchException>(() => ok.EnsureFor("ORD9", Money.Try(120)));
        Assert.EndsWith("/payment/iyzipos/checkoutform/auth/ecom/detail", fake.Calls[0].Request.RequestUri!.AbsolutePath);

        var review = await gateway.CompleteAsync(new PaymentCallback { Form = new Dictionary<string, string> { ["token"] = "tok-review" } });
        Assert.Equal(PaymentStatus.Pending, review.Status);

        var failed = await gateway.CompleteAsync(new PaymentCallback { Form = new Dictionary<string, string> { ["token"] = "tok-x" } });
        Assert.Equal(PaymentStatus.Failed, failed.Status);
        Assert.Equal("10051", failed.FailureCode);

        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(new PaymentCallback()));
    }

    [Fact]
    public async Task Iyzico_refund_and_errors()
    {
        var (gateway, fake) = Iyzico((r, _) => r.RequestUri!.AbsolutePath.EndsWith("/v2/payment/refund")
            ? (HttpStatusCode.OK, """{"status":"success","paymentId":"2345","price":50.0}""")
            : (HttpStatusCode.OK, """{"status":"failure","errorCode":"1001","errorMessage":"api bilgileri bulunamadı"}"""));

        var refund = await gateway.RefundAsync(new RefundRequest { PaymentId = "2345", Amount = Money.Try(50) });
        Assert.True(refund.Succeeded);
        Assert.Equal("50.0", JsonNode.Parse(fake.Calls[0].Body)!["price"]!.GetValue<string>());

        var e = await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CreateCheckoutAsync(Order()));
        Assert.Equal("1001", e.Code);
        Assert.Equal(502, e.StatusCode);

        await Assert.ThrowsAsync<ArgumentException>(() => gateway.CreateCheckoutAsync(new CheckoutRequest
        {
            OrderId = "X", Amount = Money.Try(1), Buyer = Order().Buyer, Items = Order().Items, ReturnUrl = "https://x"
        }));   // items do not add up to the amount
    }

    // ---- PayTR ----

    private static readonly PayTROptions PayTRSettings = new() { MerchantId = "123456", MerchantKey = "key", MerchantSalt = "salt", TestMode = true };

    private static string B64Hmac(string key, string message)
        => Convert.ToBase64String(System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(message)));

    [Fact]
    public async Task PayTR_token_request()
    {
        var fake = new FakeProvider((_, _) => (HttpStatusCode.OK, """{"status":"success","token":"abc123"}"""));
        var gateway = new PayTRGateway(new HttpClient(fake), Options.Create(PayTRSettings));

        var session = await gateway.CreateCheckoutAsync(Order());
        Assert.Equal("https://www.paytr.com/odeme/guvenli/abc123", session.PaymentPageUrl);

        var (request, body) = Assert.Single(fake.Calls);
        Assert.Equal("https://www.paytr.com/odeme/api/get-token", request.RequestUri!.ToString());
        var f = Form(body);
        Assert.Equal("12000", f["payment_amount"]);
        Assert.Equal("TL", f["currency"]);
        Assert.Equal("0", f["no_installment"]);
        Assert.Equal("3", f["max_installment"]);
        Assert.Equal("1", f["test_mode"]);
        Assert.Equal("""[["Kalem","10.00",2],["Defter","100.00",1]]""", Encoding.UTF8.GetString(Convert.FromBase64String(f["user_basket"])));

        string hash = "123456" + "85.34.78.112" + "ORD1001" + "ayse@example.com" + "12000" + f["user_basket"] + "0" + "3" + "TL" + "1";
        Assert.Equal(B64Hmac("key", hash + "salt"), f["paytr_token"]);

        await Assert.ThrowsAsync<ArgumentException>(() => gateway.CreateCheckoutAsync(Order("ORD-1001")));
    }

    [Fact]
    public async Task PayTR_notification_is_verified()
    {
        var gateway = new PayTRGateway(new HttpClient(new FakeProvider((_, _) => (HttpStatusCode.OK, "{}"))), Options.Create(PayTRSettings));
        var form = new Dictionary<string, string>
        {
            ["merchant_oid"] = "ORD1001", ["status"] = "success", ["total_amount"] = "12350",
            ["hash"] = B64Hmac("key", "ORD1001" + "salt" + "success" + "12350"), ["currency"] = "TL"
        };

        var result = await gateway.CompleteAsync(new PaymentCallback { Form = form });
        Assert.True(result.Succeeded);
        Assert.Equal(Money.Try(123.50m), result.Amount);   // with the installment fee
        Assert.Equal("OK", result.Acknowledgement);
        result.EnsureFor("ORD1001", Money.Try(120));

        form["total_amount"] = "100";   // tampered after signing
        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(new PaymentCallback { Form = form }));

        var failed = new Dictionary<string, string>
        {
            ["merchant_oid"] = "ORD1001", ["status"] = "failed", ["total_amount"] = "12000",
            ["hash"] = B64Hmac("key", "ORD1001" + "salt" + "failed" + "12000"), ["failed_reason_code"] = "2", ["failed_reason_msg"] = "Yetersiz bakiye"
        };
        var outcome = await gateway.CompleteAsync(new PaymentCallback { Form = failed });
        Assert.Equal(PaymentStatus.Failed, outcome.Status);
        Assert.Equal("Yetersiz bakiye", outcome.FailureMessage);
    }

    [Fact]
    public async Task PayTR_refund()
    {
        var fake = new FakeProvider((_, _) => (HttpStatusCode.OK, """{"status":"success","is_test":1,"merchant_oid":"ORD1001","return_amount":"10.50"}"""));
        var gateway = new PayTRGateway(new HttpClient(fake), Options.Create(PayTRSettings));

        Assert.True((await gateway.RefundAsync(new RefundRequest { OrderId = "ORD1001", Amount = Money.Try(10.5m) })).Succeeded);
        var f = Form(fake.Calls[0].Body);
        Assert.Equal("10.50", f["return_amount"]);
        Assert.Equal(B64Hmac("key", "123456" + "ORD1001" + "10.50" + "salt"), f["paytr_token"]);
        Assert.EndsWith("/odeme/iade", fake.Calls[0].Request.RequestUri!.AbsolutePath);
    }

    // ---- Stripe ----

    private static readonly TestClock StripeClock = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));

    private static (StripeGateway, FakeProvider) Stripe(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer)
    {
        var fake = new FakeProvider(answer);
        var gateway = new StripeGateway(new HttpClient(fake),
            Options.Create(new StripeOptions { SecretKey = "sk_test_1", WebhookSecret = "whsec_test" }), clock: StripeClock);
        return (gateway, fake);
    }

    [Fact]
    public async Task Stripe_checkout_session()
    {
        var (gateway, fake) = Stripe((_, _) => (HttpStatusCode.OK, """{"id":"cs_test_1","url":"https://checkout.stripe.com/c/pay/cs_test_1","expires_at":1800086400}"""));
        var session = await gateway.CreateCheckoutAsync(Order());
        Assert.Equal("cs_test_1", session.Token);

        var (request, body) = Assert.Single(fake.Calls);
        Assert.Equal("Bearer sk_test_1", request.Headers.Authorization!.ToString());
        Assert.Equal("checkout-ORD1001-12000", request.Headers.GetValues("Idempotency-Key").Single());
        var f = Form(body);
        Assert.Equal("payment", f["mode"]);
        Assert.Equal("ORD1001", f["client_reference_id"]);
        Assert.Equal("try", f["line_items[0][price_data][currency]"]);
        Assert.Equal("1000", f["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("2", f["line_items[0][quantity]"]);
        Assert.Equal("Defter", f["line_items[1][price_data][product_data][name]"]);
    }

    private static PaymentCallback StripeEvent(string json, long timestamp, string secret = "whsec_test")
    {
        string signature = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{json}")));
        return new PaymentCallback
        {
            Body = json,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Stripe-Signature"] = $"t={timestamp},v1={signature},v0=ignored" }
        };
    }

    [Fact]
    public async Task Stripe_webhooks_are_verified()
    {
        var (gateway, _) = Stripe((_, _) => (HttpStatusCode.OK, "{}"));
        const string completed = """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_test_1","client_reference_id":"ORD1001","payment_status":"paid","amount_total":12000,"currency":"try","payment_intent":"pi_1"}}}""";
        long now = 1_800_000_000;

        var result = await gateway.CompleteAsync(StripeEvent(completed, now - 10));
        Assert.True(result.Succeeded);
        Assert.Equal("pi_1", result.PaymentId);
        Assert.Equal(Money.Try(120), result.Amount);
        result.EnsureFor("ORD1001", Money.Try(120));

        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(StripeEvent(completed, now - 1000)));          // replay
        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(StripeEvent(completed, now, "whsec_other"))); // wrong secret
        var tampered = StripeEvent(completed, now);
        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(new PaymentCallback
        {
            Body = tampered.Body.Replace("12000", "100"), Headers = tampered.Headers
        }));
        await Assert.ThrowsAsync<PaymentCallbackException>(() => gateway.CompleteAsync(new PaymentCallback { Body = completed }));

        var pending = await gateway.CompleteAsync(StripeEvent(completed.Replace("\"paid\"", "\"unpaid\""), now));
        Assert.Equal(PaymentStatus.Pending, pending.Status);
        var failed = await gateway.CompleteAsync(StripeEvent(completed.Replace("checkout.session.completed", "checkout.session.async_payment_failed"), now));
        Assert.Equal(PaymentStatus.Failed, failed.Status);
        var other = await gateway.CompleteAsync(StripeEvent(completed.Replace("checkout.session.completed", "customer.created"), now));
        Assert.Equal(PaymentStatus.Ignored, other.Status);
    }

    [Fact]
    public async Task Stripe_refund_and_errors()
    {
        var (gateway, fake) = Stripe((r, _) => r.RequestUri!.AbsolutePath == "/v1/refunds"
            ? (HttpStatusCode.OK, """{"id":"re_1","status":"succeeded"}""")
            : (HttpStatusCode.BadRequest, """{"error":{"code":"parameter_invalid","message":"Invalid currency"}}"""));

        var refund = await gateway.RefundAsync(new RefundRequest { PaymentId = "pi_1", Amount = Money.Try(50) });
        Assert.True(refund.Succeeded);
        Assert.Equal("re_1", refund.RefundId);
        Assert.Equal("5000", Form(fake.Calls[0].Body)["amount"]);

        var e = await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CreateCheckoutAsync(Order()));
        Assert.Equal("parameter_invalid", e.Code);
        Assert.Equal("Invalid currency", e.Message);
    }

    // ---- registration and callbacks ----

    [Fact]
    public void Gateways_by_name_and_default()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:Payments:Default"] = "PayTR",
            ["IronNet:Services:Payments:Iyzico:ApiKey"] = "k", ["IronNet:Services:Payments:Iyzico:SecretKey"] = "s",
            ["IronNet:Services:Payments:PayTR:MerchantId"] = "1", ["IronNet:Services:Payments:PayTR:MerchantKey"] = "k",
            ["IronNet:Services:Payments:PayTR:MerchantSalt"] = "s"
        }).Build();
        var services = new ServiceCollection();
        services.AddIronNetPayments(configuration).AddIyzico().AddPayTR();
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();

        var gateways = scope.ServiceProvider.GetRequiredService<IPaymentGateways>();
        Assert.Equal(["iyzico", "paytr"], gateways.Names);
        Assert.IsType<PayTRGateway>(gateways.Default);
        Assert.IsType<IyzicoGateway>(gateways.Get("IYZICO"));
        Assert.IsType<PayTRGateway>(scope.ServiceProvider.GetRequiredService<IPaymentGateway>());
        Assert.Throws<InvalidOperationException>(() => gateways.Get("stripe"));
        Assert.Equal("1", sp.GetRequiredService<IOptions<PayTROptions>>().Value.MerchantId);
    }

    [Fact]
    public async Task Callbacks_are_read_from_the_request_with_the_raw_body()
    {
        var context = new DefaultHttpContext();
        byte[] body = Encoding.UTF8.GetBytes("merchant_oid=ORD1&status=success&total_amount=100&hash=a%2Bb%3D");
        context.Request.Body = new MemoryStream(body);
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.ContentLength = body.Length;
        context.Request.Headers["Stripe-Signature"] = "t=1,v1=x";

        var callback = await PaymentCallback.ReadAsync(context.Request);
        Assert.Equal("a+b=", callback.Field("hash"));
        Assert.Equal("merchant_oid=ORD1&status=success&total_amount=100&hash=a%2Bb%3D", callback.Body);
        Assert.Equal("t=1,v1=x", callback.Header("stripe-signature"));
        Assert.Equal(0, context.Request.Body.Position);
    }
}
