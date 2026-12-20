using IronNet.Behaviors.Internal;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using IronNet.Core.Locking;
using IronNet.Core.MultiTenancy;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Runs a [SingleInstance] request under an <see cref="IDistributedLock"/>. It sits outside the
/// transaction, so the lock is released only after the commit: the next request reads the
/// committed data. The handler's token is cancelled when the lock is lost.
/// </summary>
public class SingleInstanceBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly SingleInstanceAttribute? Attribute = typeof(TRequest)
        .GetCustomAttributes(typeof(SingleInstanceAttribute), inherit: true)
        .Cast<SingleInstanceAttribute>()
        .SingleOrDefault();

    private readonly IDistributedLock? _locks;
    private readonly ICurrentUserService? _currentUser;
    private readonly ILocalizationService? _localization;
    private readonly ITenantContext? _tenant;

    public SingleInstanceBehavior(IDistributedLock? locks = null, ICurrentUserService? currentUser = null,
        ILocalizationService? localization = null, ITenantContext? tenant = null)
    {
        _locks = locks;
        _currentUser = currentUser;
        _localization = localization;
        _tenant = tenant;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attribute is null) return await next(cancellationToken);
        if (_locks is null)
            throw new InvalidOperationException($"{typeof(TRequest).Name} is [SingleInstance] but no IDistributedLock is registered: call AddIronNetRedisCache or AddIronNetMemoryCache.");

        string key = Attribute.Key.Length == 0 ? typeof(TRequest).Name : KeyTemplate.Resolve(Attribute.Key, request);
        if (Attribute.PerUser) key = $"{key}:user:{CachingBehavior<TRequest, TResponse>.UserSegment(_currentUser)}";
        key = CachingBehavior<TRequest, TResponse>.TenantScope(_tenant) + key;

        var handle = await _locks.TryAcquireAsync(key, TimeSpan.FromSeconds(Attribute.LifetimeSeconds),
            TimeSpan.FromSeconds(Attribute.WaitSeconds), cancellationToken);
        if (handle is null)
            throw new LockNotAcquiredException(key, _localization?.Translate("Exceptions.Lock.Busy"));

        await using (handle)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, handle.Lost);
            return await next(linked.Token);
        }
    }
}
