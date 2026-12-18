using IronNet.Core.Attributes;
using IronNet.Core.Caching;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Verifies, on every authenticated request, that the current user's
/// account is still in good standing — active and not locked out. A
/// JWT's validity alone only proves the token was signed correctly and
/// hasn't expired; it says nothing about whether the account has since
/// been deactivated or locked, since that state can change after the
/// token was issued.
/// <para>
/// Status is read from cache (via <see cref="ICacheService"/>) rather
/// than a database, so a ban/lock takes effect on the very next request
/// instead of waiting for the token to expire, without paying the cost
/// of a database round-trip on every single request — and without the
/// framework needing any knowledge of the consuming application's user
/// schema.
/// </para>
/// <para>
/// The consuming application is responsible for writing a
/// <see cref="UserStatusCacheEntry"/> to <see cref="CacheKeys.User"/>
/// at login time (and updating it whenever a user's status changes,
/// e.g. an admin banning or locking an account). If no entry is found —
/// due to the cache being flushed, the entry expiring, or the write
/// having been skipped entirely — this behavior fails closed and treats
/// the request as unauthenticated, rather than silently trusting an
/// unverifiable user.
/// </para>
/// </summary>
public class UserVerificationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ICacheService _cacheService;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILocalizationService _localizationService;

    public UserVerificationBehavior(ICacheService cacheService, ICurrentUserService currentUserService, ILocalizationService localizationService)
    {
        _cacheService = cacheService;
        _currentUserService = currentUserService;
        _localizationService = localizationService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        bool isAnonymousAllowed = typeof(TRequest)
            .GetCustomAttributes(typeof(AllowAnonymousRequestAttribute), inherit: true)
            .Any();

        // Anonymous requests have no user to verify, and unauthenticated
        // requests are already rejected by AuthorizationBehavior before
        // this point is ever reached.
        if (isAnonymousAllowed || !_currentUserService.IsAuthenticated)
            return await next(cancellationToken);

        // A missing or malformed UserId at this point indicates a
        // malformed/tampered token — treat it as unauthenticated rather
        // than silently letting the request through.
        if (!Guid.TryParse(_currentUserService.UserId, out var userId))
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.Unauthenticated"));

        string cacheKey = CacheKeys.User(userId);
        var status = await _cacheService.GetAsync<UserStatusCacheEntry>(cacheKey, cancellationToken);

        // No cached status found (e.g. cache flushed, entry expired, or
        // the consuming application never wrote one at login) -> fail
        // closed rather than silently trusting an unverifiable user.
        if (status is null)
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.StatusUnavailable"));

        if (!status.IsActive)
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.Inactive"));

        if (status.IsLocked)
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.Locked"));

        // A session signed out from another device: its access token is still
        // validly signed, so the revoked-family marker is what ends it now
        // instead of at token expiry.
        string? familyId = _currentUserService.FamilyId;
        if (!string.IsNullOrEmpty(familyId) && await _cacheService.HasAsync(CacheKeys.TokenFamilyRevokedKey(familyId), cancellationToken))
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.Unauthenticated"));

        return await next(cancellationToken);
    }
}