using System.Net;
using System.Text;
using IronNet.Caching.Memory;
using IronNet.Core.Interfaces;
using IronNet.Core.Net;
using IronNet.Webhooks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests;

public class WebhookTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_767_225_600);

    [Fact]
    public void Signature_round_trip_rotation_and_expiry()
    {
        string header = WebhookSignature.Create("{\"id\":1}", "old-secret", Now);

        Assert.True(WebhookSignature.Verify("{\"id\":1}", header, ["new-secret", "old-secret"], Now.AddSeconds(30), TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify("{\"id\":2}", header, ["old-secret"], Now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify("{\"id\":1}", header, ["other"], Now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify("{\"id\":1}", header, ["old-secret"], Now.AddMinutes(10), TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify("{\"id\":1}", "v1=abc", ["old-secret"], Now, TimeSpan.FromMinutes(5)));
    }

    [Theory]
    [InlineData("http://example.com/hook")]
    [InlineData("https://127.0.0.1/hook")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[::1]/hook")]
    [InlineData("ftp://example.com/hook")]
    public void Unsafe_targets_are_refused(string url)
        => Assert.Throws<WebhookTargetException>(() => WebhookSender.ValidateUrl(url, new WebhookOptions()));

    [Fact]
    public void Public_https_targets_are_allowed()
        => WebhookSender.ValidateUrl("https://hooks.example.com/in", new WebhookOptions());

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    public void Address_classification(string address, bool isPublic)
        => Assert.Equal(isPublic, IpAddressClassifier.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Incoming_requests_are_verified_and_replays_rejected()
    {
        var services = new ServiceCollection()
            .AddSingleton<ICacheService>(new MemoryCacheService())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        HttpContext Request(string body, string signature, string id)
        {
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            context.Request.Headers[WebhookSignature.HeaderName] = signature;
            context.Request.Headers["X-Webhook-Id"] = id;
            return context;
        }

        string body = "{\"event\":\"paid\"}";
        string signature = WebhookSignature.Create(body, "s3cret", DateTimeOffset.UtcNow);

        var first = Request(body, signature, "d1");
        Assert.True(await WebhookRequestVerifier.VerifyAsync(first, ["s3cret"]));
        Assert.Equal(body, await new StreamReader(first.Request.Body).ReadToEndAsync()); // body still readable

        Assert.False(await WebhookRequestVerifier.VerifyAsync(Request(body, signature, "d1"), ["s3cret"]));
        Assert.False(await WebhookRequestVerifier.VerifyAsync(Request(body + " ", signature, "d2"), ["s3cret"]));
    }
}
