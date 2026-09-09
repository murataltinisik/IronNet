using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

public class CachingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly ICacheService _cacheService;

    public CachingBehavior(ICacheService cacheService)
    {
        _cacheService = cacheService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var cacheableAttribute = typeof(TRequest)
            .GetCustomAttributes(typeof(CacheableAttribute), inherit: true)
            .Cast<CacheableAttribute>()
            .SingleOrDefault();

        // No [Cacheable] attribute -> run normally, no caching involved.
        if (cacheableAttribute is null)
            return await next(cancellationToken);

        // RememberAsync handles both cases internally: returns the cached
        // value if present, otherwise invokes the factory (which runs the
        // actual handler via next()), caches the result, and returns it.
        var result = await _cacheService.RememberAsync(
            cacheableAttribute.CacheKey,
            () => next(cancellationToken),
            TimeSpan.FromMinutes(cacheableAttribute.ExpirationInMinutes),
            cancellationToken);

        return result!;
    }
}