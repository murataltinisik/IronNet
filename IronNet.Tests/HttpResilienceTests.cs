using System.Net;
using IronNet.Http;
using IronNet.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Xunit;

namespace IronNet.Tests;

public class HttpResilienceTests
{
    private sealed class FakeHandler(Func<int, HttpResponseMessage> answer, TimeSpan? delay = null) : HttpMessageHandler
    {
        public int Calls;
        public readonly List<HttpRequestMessage> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var n = Interlocked.Increment(ref Calls);
            lock (Requests) Requests.Add(request);
            if (delay is { } d) await Task.Delay(d, cancellationToken);
            return answer(n);
        }
    }

    private static HttpClient Client(FakeHandler handler, Action<HttpResilienceOptions>? configure = null, IHttpContextAccessor? accessor = null, bool defaults = false)
    {
        var services = new ServiceCollection();
        if (accessor is not null) services.AddSingleton(accessor);
        if (defaults)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IronNet:Services:Http:RetryDelaySeconds"] = "0.01"
            }).Build();
            services.AddIronNetHttpDefaults(config);
            services.AddHttpClient("t").ConfigurePrimaryHttpMessageHandler(() => handler);
        }
        else
        {
            services.AddHttpClient("t").ConfigurePrimaryHttpMessageHandler(() => handler)
                .AddIronNetResilience(o => { o.RetryDelaySeconds = 0.01; configure?.Invoke(o); });
        }
        var client = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("t");
        client.BaseAddress = new Uri("http://example.test/");
        return client;
    }

    [Fact]
    public async Task Transient_errors_are_retried_for_safe_methods()
    {
        var handler = new FakeHandler(n => new HttpResponseMessage(n < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        var response = await Client(handler).GetAsync("x");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Post_is_not_retried_unless_allowed()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var response = await Client(handler).PostAsync("x", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, handler.Calls);

        var allowed = new FakeHandler(n => new HttpResponseMessage(n < 2 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        response = await Client(allowed, o => o.RetryUnsafeMethods = true).PostAsync("x", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, allowed.Calls);
    }

    [Fact]
    public async Task Client_errors_are_not_retried()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        await Client(handler).GetAsync("x");
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Slow_attempts_time_out_and_are_retried()
    {
        var slow = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK), TimeSpan.FromSeconds(30));
        var client = Client(slow, o => { o.AttemptTimeoutSeconds = 0.1; o.TotalTimeoutSeconds = 10; o.Retries = 2; });
        await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync("x"));
        Assert.Equal(3, slow.Calls);
    }

    [Fact]
    public async Task Circuit_opens_after_repeated_failures()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var client = Client(handler, o => { o.Retries = 0; o.BreakerMinimumThroughput = 4; o.BreakDurationSeconds = 30; });
        for (var i = 0; i < 4; i++) await client.GetAsync("x");
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.GetAsync("x"));
        Assert.Equal(4, handler.Calls);
    }

    [Fact]
    public async Task Defaults_apply_to_every_client_and_send_the_correlation_id()
    {
        var context = new DefaultHttpContext();
        context.Items[CorrelationIdMiddleware.HttpContextItemKey] = "corr-42";
        var handler = new FakeHandler(n => new HttpResponseMessage(n < 2 ? HttpStatusCode.BadGateway : HttpStatusCode.OK));
        var response = await Client(handler, accessor: new HttpContextAccessor { HttpContext = context }, defaults: true).GetAsync("x");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, handler.Calls);
        Assert.All(handler.Requests, r => Assert.Equal("corr-42", r.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single()));
    }

    [Fact]
    public void Invalid_options_are_reported()
    {
        var errors = new HttpResilienceOptions { AttemptTimeoutSeconds = 30, TotalTimeoutSeconds = 10 }.Validate().ToList();
        Assert.Contains(errors, e => e.StartsWith("TotalTimeoutSeconds"));
    }
}
