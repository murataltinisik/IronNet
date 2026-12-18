using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Messaging;
using IronNet.Messaging;
using IronNet.Notifications;
using IronNet.Testing;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class MessagingTests
{
    private sealed class Gateway(Func<HttpRequestMessage, string, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        public readonly List<(HttpRequestMessage Request, string Body)> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add((request, body));
            var (status, json) = respond(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Theory]
    [InlineData("0532 123 45 67", "+905321234567", "5321234567")]
    [InlineData("532-123-4567", "+905321234567", "5321234567")]
    [InlineData("905321234567", "+905321234567", "5321234567")]
    [InlineData("+90 532 123 45 67", "+905321234567", "5321234567")]
    [InlineData("+1 (415) 555-0100", "+14155550100", "14155550100")]
    [InlineData("0049 30 1234567", "+49301234567", "49301234567")]
    public void Phone_numbers_are_normalized(string input, string e164, string national)
    {
        Assert.Equal(e164, PhoneNumbers.ToE164(input));
        Assert.Equal(national, PhoneNumbers.ToNational(input));
    }

    [Fact]
    public async Task Netgsm_sends_basic_auth_and_turkish_encoding()
    {
        var gateway = new Gateway((_, _) => (HttpStatusCode.OK, """{"code":"00","jobid":"J1","description":"queued"}"""));
        var sender = new NetgsmSmsSender(new HttpClient(gateway), Options.Create(new NetgsmOptions { UserCode = "850", Password = "pw", Header = "SHOP" }));

        Assert.Equal("J1", (await sender.SendAsync(new SmsMessage("0532 123 45 67", "Şifreniz: 1234"))).MessageId);
        var (request, body) = gateway.Requests.Single();
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("850:pw")), request.Headers.Authorization!.ToString());
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal(("SHOP", "TR", "5321234567", "Şifreniz: 1234"), (json.GetProperty("msgheader").GetString(), json.GetProperty("encoding").GetString(),
            json.GetProperty("messages")[0].GetProperty("no").GetString(), json.GetProperty("messages")[0].GetProperty("msg").GetString()));

        var refused = new NetgsmSmsSender(new HttpClient(new Gateway((_, _) => (HttpStatusCode.OK, """{"code":"40","description":"header"}"""))),
            Options.Create(new NetgsmOptions { UserCode = "850", Password = "pw", Header = "X" }));
        var error = await Assert.ThrowsAsync<MessagingException>(() => refused.SendAsync(new SmsMessage("5321234567", "x")));
        Assert.Contains("40", error.Message);
    }

    [Fact]
    public async Task Ileti_merkezi_signs_the_key_with_the_secret()
    {
        var gateway = new Gateway((_, _) => (HttpStatusCode.OK, """{"response":{"status":{"code":"200","message":"OK"},"order":{"id":"777"}}}"""));
        var sender = new IletiMerkeziSmsSender(new HttpClient(gateway), Options.Create(new IletiMerkeziOptions { ApiKey = "key", ApiSecret = "secret", Sender = "SHOP" }));

        Assert.Equal("777", (await sender.SendAsync(new SmsMessage("05321234567", "Merhaba"))).MessageId);
        var request = JsonDocument.Parse(gateway.Requests.Single().Body).RootElement.GetProperty("request");
        string expected = Convert.ToHexString(HMACSHA256.HashData("secret"u8.ToArray(), "key"u8.ToArray())).ToLowerInvariant();
        Assert.Equal(expected, request.GetProperty("authentication").GetProperty("hash").GetString());
        Assert.Equal("5321234567", request.GetProperty("order").GetProperty("message").GetProperty("receipents").GetProperty("number")[0].GetString());

        var refused = new IletiMerkeziSmsSender(new HttpClient(new Gateway((_, _) => (HttpStatusCode.OK, """{"response":{"status":{"code":"401","message":"auth"}}}"""))),
            Options.Create(new IletiMerkeziOptions { ApiKey = "k", ApiSecret = "s", Sender = "S" }));
        await Assert.ThrowsAsync<MessagingException>(() => refused.SendAsync(new SmsMessage("5321234567", "x")));
    }

    [Fact]
    public async Task Twilio_posts_e164_numbers_and_reports_errors()
    {
        var gateway = new Gateway((_, body) => body.Contains("Body=ok")
            ? (HttpStatusCode.Created, """{"sid":"SM1","status":"queued"}""")
            : (HttpStatusCode.BadRequest, """{"code":21211,"message":"Invalid 'To' Phone Number"}"""));
        var sender = new TwilioSmsSender(new HttpClient(gateway), Options.Create(new TwilioOptions { AccountSid = "AC1", AuthToken = "t", From = "+15005550006" }));

        Assert.Equal("SM1", (await sender.SendAsync(new SmsMessage("0532 123 45 67", "ok"))).MessageId);
        Assert.EndsWith("/Accounts/AC1/Messages.json", gateway.Requests[0].Request.RequestUri!.AbsolutePath);
        Assert.Contains("To=%2B905321234567", gateway.Requests[0].Body);

        var error = await Assert.ThrowsAsync<MessagingException>(() => sender.SendAsync(new SmsMessage("5321234567", "bad")));
        Assert.Contains("21211", error.Message);
    }

    [Fact]
    public async Task Fcm_signs_a_service_account_token_caches_it_and_reports_dead_tokens()
    {
        using var key = RSA.Create(2048);
        string account = JsonSerializer.Serialize(new
        {
            project_id = "shop-app", client_email = "push@shop-app.iam.gserviceaccount.com",
            private_key = key.ExportPkcs8PrivateKeyPem(), token_uri = "https://oauth2.googleapis.com/token"
        });

        var gateway = new Gateway((request, body) =>
        {
            if (request.RequestUri!.Host == "oauth2.googleapis.com")
            {
                // The assertion is an RS256 JWT signed with the account's key.
                string jwt = Uri.UnescapeDataString(body.Split("assertion=")[1]);
                var parts = jwt.Split('.');
                bool valid = key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var claims = JsonDocument.Parse(Base64Url(parts[1])).RootElement;
                return valid && claims.GetProperty("scope").GetString()!.EndsWith("firebase.messaging")
                    ? (HttpStatusCode.OK, """{"access_token":"ya29.x","expires_in":3600}""")
                    : (HttpStatusCode.BadRequest, "{}");
            }
            Assert.Equal("Bearer ya29.x", request.Headers.Authorization!.ToString());
            Assert.Equal("/v1/projects/shop-app/messages:send", request.RequestUri.AbsolutePath);
            return body.Contains("dead-token")
                ? (HttpStatusCode.NotFound, """{"error":{"status":"NOT_FOUND","details":[{"errorCode":"UNREGISTERED"}]}}""")
                : (HttpStatusCode.OK, """{"name":"projects/shop-app/messages/1"}""");
        });

        var push = new FcmPushSender(new HttpClient(gateway), Options.Create(new FcmOptions { ServiceAccountJson = account }));
        var result = await push.SendAsync(new PushMessage { Tokens = ["phone", "dead-token", "tablet"], Title = "Kargo", Data = new Dictionary<string, string> { ["orderId"] = "7" } });
        Assert.Equal(2, result.Sent);
        Assert.Equal(["dead-token"], result.InvalidTokens);

        await push.SendAsync(new PushMessage { Tokens = ["phone"], Title = "Again" });
        Assert.Single(gateway.Requests, r => r.Request.RequestUri!.Host == "oauth2.googleapis.com");
        Assert.Contains("\"orderId\":\"7\"", gateway.Requests.First(r => r.Body.Contains("Kargo")).Body);
    }

    private static byte[] Base64Url(string value)
    {
        string s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    private sealed class Cleanup : IPushTokenCleanup
    {
        public readonly List<string> Removed = [];
        public Task RemoveAsync(string userId, IReadOnlyList<string> tokens, CancellationToken cancellationToken)
        {
            Removed.AddRange(tokens.Select(t => $"{userId}:{t}"));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Notification_channels_text_and_push_and_drop_dead_tokens()
    {
        var sms = new TestSmsSender();
        var push = new TestPushSender { DeadTokens = { "old" } };
        var cleanup = new Cleanup();
        var recipient = new NotificationRecipient { UserId = "u1", PhoneNumber = "05321234567", PushTokens = ["new", "old"] };
        var message = new NotificationMessage { Type = "order.shipped", Title = "Kargoda", Body = "Siparişiniz yolda", Link = "/orders/7" };

        await new SmsNotificationChannel(sms).DeliverAsync(message, recipient, default);
        await new PushNotificationChannel(push, cleanup).DeliverAsync(message, recipient, default);

        Assert.Equal(new SmsMessage("05321234567", "Kargoda: Siparişiniz yolda"), sms.Sent.Single());
        Assert.Equal(("order.shipped", "/orders/7"), (push.Sent.Single().Data["type"], push.Sent.Single().Data["link"]));
        Assert.Equal(["u1:old"], cleanup.Removed);
    }
}
