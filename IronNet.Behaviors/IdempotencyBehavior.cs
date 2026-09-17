using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

public class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly ICacheService _cacheService;

    public IdempotencyBehavior(ICacheService cacheService)
    {
        _cacheService = cacheService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var attribute = typeof(TRequest)
            .GetCustomAttributes(typeof(IdempotentAttribute), inherit: true)
            .Cast<IdempotentAttribute>()
            .SingleOrDefault();

        if (attribute is null || request is not IIdempotentRequest idempotentRequest)
        {
            return await next(cancellationToken);
        }

        string cacheKey = $"Idempotency:{typeof(TRequest).Name}:{idempotentRequest.IdempotencyKey}";

        // RememberAsync checks the cache first. If a result already exists
        // for this key, the factory below (which wraps the actual handler
        // execution) is never invoked — the cached result is returned directly.
        var result = await _cacheService.RememberAsync(
            cacheKey,
            async () => await next(cancellationToken),
            TimeSpan.FromMinutes(attribute.ExpirationInMinutes),
            cancellationToken);

        return result!;
    }
}