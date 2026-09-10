using System.Text.RegularExpressions;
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
        
        // Resolve placeholders like "{Page}" or "{Size}" in the cache key
        // template using the actual values from the request object, so
        // each distinct request produces a distinct cache key.
        string cacheKey = ResolveCacheKey(cacheableAttribute.CacheKey, request);

        // RememberAsync handles both cases internally: returns the cached
        // value if present, otherwise invokes the factory (which runs the
        // actual handler via next()), caches the result, and returns it.
        var result = await _cacheService.RememberAsync(
            cacheKey,
            () => next(cancellationToken),
            TimeSpan.FromMinutes(cacheableAttribute.ExpirationInMinutes),
            cancellationToken);

        return result!;
    }
    
    /// <summary>
    /// Replaces "{PropertyName}" placeholders in the given key template
    /// with the corresponding property values from the request object,
    /// via reflection.
    /// </summary>
    private static string ResolveCacheKey(string keyTemplate, TRequest request)
    {
        return Regex.Replace(keyTemplate, @"\{(\w+)\}", match =>
        {
            string propertyName = match.Groups[1].Value;
            var property = typeof(TRequest).GetProperty(propertyName);

            // If the placeholder doesn't match any property, leave it
            // unresolved rather than throwing — makes misconfiguration
            // visible in the resulting cache key instead of crashing.
            return property?.GetValue(request)?.ToString() ?? match.Value;
        });
    }
}