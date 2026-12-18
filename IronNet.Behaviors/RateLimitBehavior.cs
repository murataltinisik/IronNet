using IronNet.Core.Diagnostics;
using System.Reflection;
using IronNet.Behaviors.Options;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors;

/// <summary>
/// Limits how often one IP may send one request type. Limits come from
/// [RateLimit] on the request, otherwise from RateLimitOptions. A client
/// that exceeds the limit is banned for the window, doubling with every
/// repeated violation up to MaxBanHours. [SkipRateLimit] opts out.
/// <para>
/// The client IP comes from IIpService, which only honours X-Forwarded-For
/// from trusted proxies, so the limit cannot be dodged by sending a new
/// header value with every request.
/// </para>
/// </summary>
public class RateLimitBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private static readonly bool IsSkipped = typeof(TRequest).GetCustomAttributes<SkipRateLimitAttribute>(inherit: true).Any();
    private static readonly RateLimitAttribute? Override = typeof(TRequest).GetCustomAttribute<RateLimitAttribute>(inherit: true);

    private readonly IIpService _ipService;
    private readonly ICacheService _cacheService;
    private readonly ILocalizationService _localizationService;
    private readonly RateLimitOptions _options;

    public RateLimitBehavior(IIpService ipService, ICacheService cacheService, ILocalizationService localizationService)
        : this(ipService, cacheService, localizationService, Microsoft.Extensions.Options.Options.Create(new RateLimitOptions())) { }

    public RateLimitBehavior(IIpService ipService, ICacheService cacheService, ILocalizationService localizationService, IOptions<RateLimitOptions> options)
    {
        _ipService = ipService;
        _cacheService = cacheService;
        _localizationService = localizationService;
        _options = options.Value;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (IsSkipped) return await next(cancellationToken);

        // No HTTP request (background job, test): there is no caller to limit.
        var ipAddress = _ipService.GetIpAddress();
        if (ipAddress is null) return await next(cancellationToken);

        int maxRequests = Override?.MaxRequests ?? _options.MaxRequests;
        var window = TimeSpan.FromSeconds(Override?.WindowSeconds ?? _options.WindowSeconds);
        var maxBan = TimeSpan.FromHours(_options.MaxBanHours);

        string requestName = typeof(TRequest).Name;
        string banKey = $"RateLimit:Ban:{requestName}:{ipAddress}";
        string violationKey = $"RateLimit:Violations:{requestName}:{ipAddress}";
        string counterKey = $"RateLimit:{requestName}:{ipAddress}";

        // The ban stores its end time, so the client is told the real remaining
        // wait rather than the base window.
        long bannedUntil = await _cacheService.GetAsync<long>(banKey, cancellationToken);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (bannedUntil > now)
        {
            IronNetTelemetry.Refusals.Add(1, new KeyValuePair<string, object?>("reason", "rate_limit"));
            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", bannedUntil - now));
        }

        long currentCount = await _cacheService.IncrementAsync(counterKey, amount: 1, expiration: window, cancellationToken: cancellationToken);

        if (currentCount > maxRequests)
        {
            long violationCount = await _cacheService.IncrementAsync(violationKey, amount: 1, expiration: maxBan, cancellationToken: cancellationToken);

            // 1st violation -> 1x window, 2nd -> 2x, 3rd -> 4x … capped at MaxBanHours.
            int doublings = (int)Math.Min(violationCount - 1, 30);
            var banDuration = TimeSpan.FromTicks(Math.Min(window.Ticks * (1L << doublings), maxBan.Ticks));
            long banEnds = DateTimeOffset.UtcNow.Add(banDuration).ToUnixTimeSeconds();

            await _cacheService.SetAsync(banKey, banEnds, banDuration, cancellationToken);

            IronNetTelemetry.Refusals.Add(1, new KeyValuePair<string, object?>("reason", "rate_limit"));
            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", (long)banDuration.TotalSeconds));
        }

        return await next(cancellationToken);
    }
}
