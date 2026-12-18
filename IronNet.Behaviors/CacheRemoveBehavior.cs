using IronNet.Behaviors.Internal;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Invalidates cache keys listed in [CacheRemove] after the command
/// succeeded. Keys may use "{Property}" placeholders ("Products:{Id}").
/// <para>
/// Must run OUTSIDE TransactionBehavior (registered before it; see
/// AddIronNetBehaviors). Otherwise the cache is cleared before the commit
/// and a read arriving in between re-caches the old data.
/// </para>
/// </summary>
public class CacheRemoveBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse> where TResponse : class
{
    private static readonly CacheRemoveAttribute[] Attributes = typeof(TRequest)
        .GetCustomAttributes(typeof(CacheRemoveAttribute), inherit: true)
        .Cast<CacheRemoveAttribute>()
        .ToArray();

    private readonly ICacheService _cacheService;
    private readonly ITenantContext? _tenantContext;

    public CacheRemoveBehavior(ICacheService cacheService) : this(cacheService, null) { }

    public CacheRemoveBehavior(ICacheService cacheService, ITenantContext? tenantContext)
    {
        _cacheService = cacheService;
        _tenantContext = tenantContext;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attributes.Length == 0) return await next(cancellationToken);

        // Handler (and commit) first: if it throws, the cache stays as it was.
        var response = await next(cancellationToken);

        foreach (var attribute in Attributes)
        {
            // Same tenant prefix as CachingBehavior, so the key matches.
            string key = CachingBehavior<IRequest<object>, object>.TenantScope(_tenantContext) + KeyTemplate.Resolve(attribute.CacheKey, request);

            if (attribute.IsPrefix)
            {
                await _cacheService.RemoveByPrefixAsync(key, cancellationToken);
            }
            else
            {
                await _cacheService.RemoveAsync(key, cancellationToken);
            }
        }

        return response;
    }
}
