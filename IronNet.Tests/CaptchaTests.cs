using System.Net;
using System.Text;
using IronNet.Behaviors;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;
using IronNet.Recaptcha;
using IronNet.Testing;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class CaptchaTests
{
    private sealed class Endpoint(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public string? Url;
        public string? Form;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.ToString();
            Form = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static TurnstileService Turnstile(Endpoint endpoint, params string[] hosts)
        => new(new HttpClient(endpoint), Options.Create(new TurnstileOptions { SecretKey = "ts", AllowedHostnames = hosts }), ip: new TestIpService { IpAddress = "198.51.100.7" });

    private static HCaptchaService HCaptcha(Endpoint endpoint)
        => new(new HttpClient(endpoint), Options.Create(new HCaptchaOptions { SecretKey = "hs", SiteKey = "site-1" }));

    [Fact]
    public async Task Turnstile_checks_success_host_and_sends_the_client_ip()
    {
        var ok = new Endpoint(HttpStatusCode.OK, """{"success":true,"hostname":"shop.example","action":"login"}""");
        var result = await Turnstile(ok, "shop.example").VerifyAsync("tok");
        Assert.Equal(new RecaptchaResult(true, 1.0, "login"), result);
        Assert.StartsWith("https://challenges.cloudflare.com/", ok.Url);
        Assert.Contains("remoteip=198.51.100.7", ok.Form);
        Assert.Contains("secret=ts", ok.Form);

        Assert.False((await Turnstile(ok, "other.example").VerifyAsync("tok")).IsSuccess);
        Assert.False((await Turnstile(new Endpoint(HttpStatusCode.OK, """{"success":false,"error-codes":["timeout-or-duplicate"]}""")).VerifyAsync("tok")).IsSuccess);
        Assert.False((await Turnstile(new Endpoint(HttpStatusCode.BadGateway, "")).VerifyAsync("tok")).IsSuccess);
        Assert.False((await Turnstile(new Endpoint(HttpStatusCode.OK, "<html>")).VerifyAsync("tok")).IsSuccess);
        Assert.False((await Turnstile(ok).VerifyAsync("")).IsSuccess);
        Assert.False((await Turnstile(ok).VerifyAsync(new string('a', 5000))).IsSuccess);
    }

    [Fact]
    public async Task HCaptcha_sends_the_site_key_and_turns_risk_into_score()
    {
        var plain = new Endpoint(HttpStatusCode.OK, """{"success":true,"hostname":"shop.example"}""");
        Assert.Equal(new RecaptchaResult(true, 1.0, null, HasActions: false), await HCaptcha(plain).VerifyAsync("tok"));
        Assert.Contains("sitekey=site-1", plain.Form);

        var risky = await HCaptcha(new Endpoint(HttpStatusCode.OK, """{"success":true,"score":0.8}""")).VerifyAsync("tok");
        Assert.Equal(0.2, risky.Score, 3);
    }

    [RequireRecaptcha(Action = "login", MinimumScore = 0.5)]
    private sealed class LoginCommand : MediatR.IRequest<int>, IRecaptchaRequest
    {
        public string RecaptchaToken { get; set; } = "tok";
    }

    private sealed class Fixed(RecaptchaResult result) : IRecaptchaService
    {
        public Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    [Fact]
    public async Task The_behavior_checks_actions_only_for_providers_that_have_them()
    {
        async Task<bool> Passes(RecaptchaResult result)
        {
            var behavior = new RequireRecaptchaBehavior<LoginCommand, int>(new Fixed(result), new TestLocalization());
            try { await behavior.Handle(new LoginCommand(), _ => Task.FromResult(1), default); return true; }
            catch (RecaptchaValidationException) { return false; }
        }

        Assert.True(await Passes(new RecaptchaResult(true, 1, "login")));
        Assert.False(await Passes(new RecaptchaResult(true, 1, "register")));
        Assert.False(await Passes(new RecaptchaResult(true, 1, null)));
        Assert.True(await Passes(new RecaptchaResult(true, 0.9, null, HasActions: false)));
        Assert.False(await Passes(new RecaptchaResult(true, 0.2, null, HasActions: false)));
    }
}
