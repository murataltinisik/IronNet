using System.Reflection;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

public class RateLimitBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private const int MaxRequests = 10;
    private static readonly TimeSpan BaseWindow = TimeSpan.FromMinutes(1);

    // Caps the exponential growth so a single client can't end up banned
    // for an absurdly long time (e.g. weeks) from repeated violations.
    private static readonly TimeSpan MaxBanDuration = TimeSpan.FromHours(24);

    private readonly IIpService _ipService;
    private readonly ICacheService _cacheService;
    private readonly ILocalizationService _localizationService;

    public RateLimitBehavior(IIpService ipService, ICacheService cacheService, ILocalizationService localizationService)
    {
        _ipService = ipService;
        _cacheService = cacheService;
        _localizationService = localizationService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        bool isSkip = typeof(TRequest).GetCustomAttributes<SkipRateLimitAttribute>(inherit: true).Any();
        if(isSkip) return await next(cancellationToken);
        
        var ipAddress = _ipService.GetIpAddress();
        if (ipAddress is null) return await next(cancellationToken);

        string requestName = typeof(TRequest).Name;
        string banKey = $"RateLimit:Ban:{requestName}:{ipAddress}";
        string violationKey = $"RateLimit:Violations:{requestName}:{ipAddress}";
        string counterKey = $"RateLimit:{requestName}:{ipAddress}";

        // If this client is currently serving a penalty, reject immediately
        // without even touching the normal request counter.
        if (await _cacheService.HasAsync(banKey, cancellationToken))
        {
            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", args: BaseWindow.TotalSeconds));
        }

        long currentCount = await _cacheService.IncrementAsync(counterKey, amount: 1, expiration: BaseWindow, cancellationToken: cancellationToken);

        if (currentCount > MaxRequests)
        {
            // Track how many times this client has violated the limit,
            // keeping the violation count alive far longer than the
            // request window itself so repeated offenses compound.
            long violationCount = await _cacheService.IncrementAsync(violationKey, amount: 1, expiration: MaxBanDuration, cancellationToken: cancellationToken);

            // Exponential backoff: 1st violation -> 1x window, 2nd -> 2x,
            // 3rd -> 4x, and so on, capped at MaxBanDuration.
            double multiplier = Math.Pow(2, violationCount - 1);
            TimeSpan banDuration = TimeSpan.FromTicks(
                Math.Min(BaseWindow.Ticks * (long)multiplier, MaxBanDuration.Ticks));

            await _cacheService.SetAsync(banKey, true, banDuration, cancellationToken);

            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", args: banDuration.TotalSeconds));
        }

        return await next(cancellationToken);
    }
}