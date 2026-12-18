using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Executes an [Idempotent] command at most once per IdempotencyKey.
/// <list type="number">
/// <item>A stored response for the key → returned without running the handler.</item>
/// <item>Otherwise an atomic lock is taken. A duplicate arriving while the
/// first is still running cannot take it and gets 409 Conflict (previously
/// both ran, e.g. charging twice).</item>
/// <item>The response is stored for ExpirationInMinutes; a failed attempt
/// stores nothing, so the client may retry with the same key.</item>
/// </list>
/// Keys are scoped per user by default ([Idempotent(PerUser = true)]).
/// </summary>
public class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly TimeSpan LockLifetime = TimeSpan.FromMinutes(2);

    private static readonly IdempotentAttribute? Attribute = typeof(TRequest)
        .GetCustomAttributes(typeof(IdempotentAttribute), inherit: true)
        .Cast<IdempotentAttribute>()
        .SingleOrDefault();

    private readonly ICacheService _cacheService;
    private readonly ICurrentUserService? _currentUserService;
    private readonly ILocalizationService? _localizationService;
    private readonly ITenantContext? _tenantContext;

    public IdempotencyBehavior(ICacheService cacheService) : this(cacheService, null, null) { }

    public IdempotencyBehavior(ICacheService cacheService, ICurrentUserService? currentUserService, ILocalizationService? localizationService)
        : this(cacheService, currentUserService, localizationService, null) { }

    public IdempotencyBehavior(ICacheService cacheService, ICurrentUserService? currentUserService, ILocalizationService? localizationService, ITenantContext? tenantContext)
    {
        _tenantContext = tenantContext;
        _cacheService = cacheService;
        _currentUserService = currentUserService;
        _localizationService = localizationService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attribute is null
            || request is not IIdempotentRequest idempotentRequest
            || string.IsNullOrWhiteSpace(idempotentRequest.IdempotencyKey))
        {
            return await next(cancellationToken);
        }

        string scope = Attribute.PerUser ? $"{CachingBehavior<TRequest, TResponse>.UserSegment(_currentUserService)}:" : string.Empty;
        string cacheKey = $"{CachingBehavior<TRequest, TResponse>.TenantScope(_tenantContext)}Idempotency:v2:{typeof(TRequest).Name}:{scope}{idempotentRequest.IdempotencyKey}";
        string lockKey = $"{cacheKey}:lock";

        // Wrapped: for a value-type response (bool, int) a missing entry and a
        // stored false/0 would otherwise look the same.
        var stored = await _cacheService.GetAsync<StoredResponse<TResponse>>(cacheKey, cancellationToken);
        if (stored is not null) return stored.Value;

        if (!await _cacheService.SetIfNotExistsAsync(lockKey, true, LockLifetime, cancellationToken))
        {
            // Either still running, or it just finished: check once more.
            stored = await _cacheService.GetAsync<StoredResponse<TResponse>>(cacheKey, cancellationToken);
            if (stored is not null) return stored.Value;

            throw new ConflictException(
                _localizationService?.Translate("Exceptions.Idempotency.InProgress")
                ?? "The same request is already being processed.");
        }

        try
        {
            var response = await next(cancellationToken);
            await _cacheService.SetAsync(cacheKey, new StoredResponse<TResponse>(response), TimeSpan.FromMinutes(Attribute.ExpirationInMinutes), cancellationToken);
            return response;
        }
        finally
        {
            await _cacheService.RemoveAsync(lockKey, CancellationToken.None);
        }
    }
}

/// <summary>A cached idempotent response; the wrapper tells "stored" apart from "not stored" for any response type.</summary>
public sealed record StoredResponse<T>(T Value);
