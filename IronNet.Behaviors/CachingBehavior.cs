using IronNet.Behaviors.Internal;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using IronNet.Core.Querying;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Serves requests marked [Cacheable] from the cache. The key template's
/// "{Property}" placeholders are filled from the request; with
/// PerUser = true the user id is appended so one user's data is never
/// served to another. With multi-tenancy the key is prefixed with the
/// tenant ("tenant:{id}:"). Concurrent misses for the same key are collapsed by
/// ICacheService.RememberAsync (one database call, not one per request).
/// An <see cref="IFilterableRequest"/> whose template names neither {Filter}
/// nor {Sort} gets a short hash of both appended, so two filters never share
/// a cached page; the key keeps its prefix for [CacheRemove(prefix, true)].
/// </summary>
public class CachingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly CacheableAttribute? Attribute = typeof(TRequest)
        .GetCustomAttributes(typeof(CacheableAttribute), inherit: true)
        .Cast<CacheableAttribute>()
        .SingleOrDefault();

    private readonly ICacheService _cacheService;
    private readonly ICurrentUserService? _currentUserService;
    private readonly ITenantContext? _tenantContext;

    public CachingBehavior(ICacheService cacheService) : this(cacheService, null) { }

    public CachingBehavior(ICacheService cacheService, ICurrentUserService? currentUserService) : this(cacheService, currentUserService, null) { }

    public CachingBehavior(ICacheService cacheService, ICurrentUserService? currentUserService, ITenantContext? tenantContext)
    {
        _cacheService = cacheService;
        _currentUserService = currentUserService;
        _tenantContext = tenantContext;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attribute is null)
            return await next(cancellationToken);

        string cacheKey = TenantScope(_tenantContext) + KeyTemplate.Resolve(Attribute.CacheKey, request);

        if (request is IFilterableRequest filterable && !NamesQuery(Attribute.CacheKey))
            cacheKey += QuerySegment(filterable);

        if (Attribute.PerUser)
            cacheKey = $"{cacheKey}:user:{UserSegment(_currentUserService)}";

        var result = await _cacheService.RememberAsync(
            cacheKey,
            () => next(cancellationToken),
            TimeSpan.FromMinutes(Attribute.ExpirationInMinutes),
            cancellationToken);

        return result!;
    }

    private static bool NamesQuery(string template)
        => template.Contains("{" + nameof(IFilterableRequest.Filter) + "}", StringComparison.Ordinal)
           || template.Contains("{" + nameof(IFilterableRequest.Sort) + "}", StringComparison.Ordinal);

    // Hashed, not written out: filters are long, contain quotes and spaces, and are client input.
    private static string QuerySegment(IFilterableRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Filter) && string.IsNullOrWhiteSpace(request.Sort)) return string.Empty;
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes((request.Filter?.Trim() ?? "") + "\n" + (request.Sort?.Trim() ?? "")));
        return ":q:" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>
    /// Key prefix that keeps tenants apart: the same "Products:{Id}" key of
    /// two tenants must never share an entry. Empty without multi-tenancy.
    /// </summary>
    internal static string TenantScope(ITenantContext? tenant)
        => tenant?.TenantId is { Length: > 0 } id ? $"tenant:{id}:" : string.Empty;

    internal static string UserSegment(ICurrentUserService? user)
        => user is { IsAuthenticated: true, UserId: { Length: > 0 } id } ? id : "anonymous";
}
