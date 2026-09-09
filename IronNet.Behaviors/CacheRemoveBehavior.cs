using System.Reflection;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

public class CacheRemoveBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse> where TResponse : class
{
    private readonly ICacheService _cacheService;
    
    public CacheRemoveBehavior(ICacheService cacheService)
        => _cacheService = cacheService;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var cacheRemoveAttributes = typeof(TRequest)
            .GetCustomAttributes(typeof(CacheRemoveAttribute), inherit: true)
            .Cast<CacheRemoveAttribute>()
            .ToList();
        
        // No [CacheRemove] attribute -> run normally, no caching involved.
        if (!cacheRemoveAttributes.Any()) return await next(cancellationToken);
        
        // Run the actual handler first — only invalidate the cache once
        // the underlying change has actually succeeded. If the handler
        // throws, the exception propagates and the cache is left untouched.
        var response = await next(cancellationToken);
        
        foreach (var attribute in cacheRemoveAttributes)
        {
            if (attribute.IsPrefix)
            {
                await _cacheService.RemoveByPrefixAsync(attribute.CacheKey, cancellationToken);
            }
            else
            {
                await _cacheService.RemoveAsync(attribute.CacheKey, cancellationToken);
            }
        }
        
        return response;
    }
}