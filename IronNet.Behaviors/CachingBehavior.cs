using IronNet.Behaviors.Internal;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Serves requests marked [Cacheable] from the cache. The key template's
/// "{Property}" placeholders are filled from the request; with
/// PerUser = true the user id is appended so one user's data is never
/// served to another. Concurrent misses for the same key are collapsed by
/// ICacheService.RememberAsync (one database call, not one per request).
/// </summary>
public class CachingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private static readonly CacheableAttribute? Attribute = typeof(TRequest)
        .GetCustomAttributes(typeof(CacheableAttribute), inherit: true)
        .Cast<CacheableAttribute>()
        .SingleOrDefault();

    private readonly ICacheService _cacheService;
    private readonly ICurrentUserService? _currentUserService;

    public CachingBehavior(ICacheService cacheService) : this(cacheService, null) { }

    public CachingBehavior(ICacheService cacheService, ICurrentUserService? currentUserService)
    {
        _cacheService = cacheService;
        _currentUserService = currentUserService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attribute is null)
            return await next(cancellationToken);

        string cacheKey = KeyTemplate.Resolve(Attribute.CacheKey, request);

        if (Attribute.PerUser)
            cacheKey = $"{cacheKey}:user:{UserSegment(_currentUserService)}";

        var result = await _cacheService.RememberAsync(
            cacheKey,
            () => next(cancellationToken),
            TimeSpan.FromMinutes(Attribute.ExpirationInMinutes),
            cancellationToken);

        return result!;
    }

    internal static string UserSegment(ICurrentUserService? user)
        => user is { IsAuthenticated: true, UserId: { Length: > 0 } id } ? id : "anonymous";
}
