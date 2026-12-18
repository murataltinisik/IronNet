using IronNet.Core.Options;
using IronNet.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace IronNet.Http;

/// <summary>Bound from "IronNet:Services:Http".</summary>
public class HttpResilienceOptions : IValidatedOptions
{
    /// <summary>Retries after the first attempt (transient errors: 5xx, 408, 429, network errors, attempt timeouts).</summary>
    public int Retries { get; set; } = 3;
    /// <summary>First retry delay; doubles with jitter, or the server's Retry-After.</summary>
    public double RetryDelaySeconds { get; set; } = 1;
    /// <summary>
    /// Retry POST, PUT, PATCH and DELETE too. Off by default: a request whose
    /// answer was lost may already have been done (a sent SMS, a used OAuth code).
    /// </summary>
    public bool RetryUnsafeMethods { get; set; }
    public double AttemptTimeoutSeconds { get; set; } = 10;
    public double TotalTimeoutSeconds { get; set; } = 30;
    /// <summary>The circuit opens when this share of requests fails in the sampling window…</summary>
    public double BreakerFailureRatio { get; set; } = 0.5;
    /// <summary>…and at least this many requests were made.</summary>
    public int BreakerMinimumThroughput { get; set; } = 20;
    /// <summary>How long an open circuit refuses requests at once (BrokenCircuitException).</summary>
    public double BreakDurationSeconds { get; set; } = 15;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Between(Retries, 0, 10, "Retries")
        .Between(RetryDelaySeconds, 0.001, 60, "RetryDelaySeconds")
        .Between(AttemptTimeoutSeconds, 0.01, 600, "AttemptTimeoutSeconds")
        .When(TotalTimeoutSeconds <= AttemptTimeoutSeconds, "TotalTimeoutSeconds: must be longer than AttemptTimeoutSeconds.")
        .Between(BreakerFailureRatio, 0.01, 1, "BreakerFailureRatio")
        .AtLeast(BreakerMinimumThroughput, 2, "BreakerMinimumThroughput")
        .Between(BreakDurationSeconds, 0.5, 3600, "BreakDurationSeconds");
}

public static class HttpResilienceExtensions
{
    /// <summary>
    /// Every HttpClient of the application (IronNet's own included) gets the
    /// resilience pipeline and the correlation id:
    /// <c>builder.Services.AddIronNetHttpDefaults(builder.Configuration);</c>
    /// </summary>
    public static IServiceCollection AddIronNetHttpDefaults(this IServiceCollection services, IConfiguration? configuration = null)
    {
        AddOptions(services, configuration);
        services.AddHttpContextAccessor();
        services.AddTransient<CorrelationIdHandler>();
        services.ConfigureHttpClientDefaults(client => client.AddIronNetResilience().AddHttpMessageHandler<CorrelationIdHandler>());
        return services;
    }

    /// <summary>The resilience pipeline for one client, from "IronNet:Services:Http" adjusted by <paramref name="configure"/>.</summary>
    public static IHttpClientBuilder AddIronNetResilience(this IHttpClientBuilder builder, Action<HttpResilienceOptions>? configure = null)
    {
        AddOptions(builder.Services, null);
        builder.AddStandardResilienceHandler().Configure((standard, services) =>
        {
            var source = services.GetRequiredService<IOptions<HttpResilienceOptions>>().Value;
            var o = new HttpResilienceOptions
            {
                Retries = source.Retries, RetryDelaySeconds = source.RetryDelaySeconds, RetryUnsafeMethods = source.RetryUnsafeMethods,
                AttemptTimeoutSeconds = source.AttemptTimeoutSeconds, TotalTimeoutSeconds = source.TotalTimeoutSeconds,
                BreakerFailureRatio = source.BreakerFailureRatio, BreakerMinimumThroughput = source.BreakerMinimumThroughput,
                BreakDurationSeconds = source.BreakDurationSeconds
            };
            configure?.Invoke(o);
            Apply(standard, o);
        });
        return builder;
    }

    private static void Apply(HttpStandardResilienceOptions standard, HttpResilienceOptions o)
    {
        var attempt = TimeSpan.FromSeconds(o.AttemptTimeoutSeconds);
        standard.AttemptTimeout.Timeout = attempt;
        standard.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(o.TotalTimeoutSeconds);

        // The standard pipeline refuses 0 attempts; Retries = 0 turns retrying off with ShouldHandle instead.
        standard.Retry.MaxRetryAttempts = Math.Max(o.Retries, 1);
        standard.Retry.Delay = TimeSpan.FromSeconds(o.RetryDelaySeconds);
        standard.Retry.BackoffType = Polly.DelayBackoffType.Exponential;
        standard.Retry.UseJitter = true;
        if (o.Retries == 0) standard.Retry.ShouldHandle = _ => ValueTask.FromResult(false);
        else if (!o.RetryUnsafeMethods) standard.Retry.DisableForUnsafeHttpMethods();

        standard.CircuitBreaker.FailureRatio = o.BreakerFailureRatio;
        standard.CircuitBreaker.MinimumThroughput = o.BreakerMinimumThroughput;
        standard.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(o.BreakDurationSeconds);
        // The standard pipeline requires a window at least twice the attempt timeout.
        standard.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(30, o.AttemptTimeoutSeconds * 2 + 1));
    }

    private static void AddOptions(IServiceCollection services, IConfiguration? configuration)
    {
        if (configuration is not null) services.AddIronNetOptions<HttpResilienceOptions>(configuration, "IronNet:Services:Http");
        else services.AddOptions<HttpResilienceOptions>();
    }
}

/// <summary>Sends the incoming request's correlation id with outgoing calls, so one id follows the work across services.</summary>
public sealed class CorrelationIdHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains(CorrelationIdMiddleware.HeaderName)
            && accessor.HttpContext?.Items[CorrelationIdMiddleware.HttpContextItemKey] is string id && id.Length > 0)
            request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, id);
        return base.SendAsync(request, cancellationToken);
    }
}
