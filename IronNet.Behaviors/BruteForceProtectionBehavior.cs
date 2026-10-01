using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Security;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Protects login-style requests against brute-force attacks targeting a
/// single account. Unlike RateLimitBehavior, the counter is keyed on the
/// identifier being attacked (username/email), not the caller's IP, so a
/// distributed attack spread across thousands of IPs is still caught.
/// Repeated failures lock the identifier for a progressively longer time.
/// </summary>
public class BruteForceProtectionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    // Failed attempts allowed before the first lockout.
    private const int MaxAttempts = 5;

    // First lockout length; doubles with every further failure, up to MaxLockout.
    private static readonly TimeSpan BaseLockout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(30);

    // How long failed attempts are remembered. Must be well above MaxLockout,
    // otherwise the counter expires during a lockout and the escalation resets.
    private static readonly TimeSpan AttemptWindow = TimeSpan.FromHours(1);

    private readonly ICacheService _cacheService;
    private readonly ILocalizationService _localizationService;

    public BruteForceProtectionBehavior(ICacheService cacheService, ILocalizationService localizationService)
    {
        _cacheService = cacheService;
        _localizationService = localizationService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        // Not a protected request, or no identifier yet (ValidationBehavior
        // will reject an empty one later): nothing to count.
        if (request is not IBruteForceProtectedRequest protectedRequest
            || string.IsNullOrWhiteSpace(protectedRequest.LoginIdentifier))
            return await next(cancellationToken);

        string identifierHash = HashIdentifier(protectedRequest.LoginIdentifier);
        string attemptsKey = $"bruteforce:{identifierHash}:attempts";
        string lockKey = $"bruteforce:{identifierHash}:lock";

        // Stored as the Unix time the lock ends, so the remaining wait can be
        // reported to the client. A missing key reads as 0, i.e. not locked.
        long lockedUntil = await _cacheService.GetAsync<long>(lockKey, cancellationToken);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // Locked: reject before the handler runs, so attempts made during a
        // lockout neither reach the password check nor extend the lock.
        // The response is identical whether or not the account exists, so
        // it reveals nothing about which usernames/emails are registered.
        if (lockedUntil > now)
            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", lockedUntil - now));

        try
        {
            var response = await next(cancellationToken);

            // Successful login: forget earlier failures for this identifier.
            await _cacheService.RemoveAsync(attemptsKey, cancellationToken);

            return response;
        }
        catch (InvalidCredentialsException)
        {
            // Only wrong credentials count. Other failures (inactive or
            // locked account, validation errors) pass through untouched.
            long attempts = await _cacheService.IncrementAsync(attemptsKey, 1, AttemptWindow, cancellationToken);

            if (attempts >= MaxAttempts)
            {
                TimeSpan lockout = CalculateLockout(attempts);
                long unlockAt = DateTimeOffset.UtcNow.Add(lockout).ToUnixTimeSeconds();
                await _cacheService.SetAsync(lockKey, unlockAt, lockout, cancellationToken);
            }

            // Rethrow so the client still gets the normal "invalid credentials" response.
            throw;
        }
    }

    private static TimeSpan CalculateLockout(long attempts)
    {
        // Capping the exponent keeps the bit shift from overflowing.
        int doublings = (int)Math.Min(attempts - MaxAttempts, 10);
        var lockout = TimeSpan.FromTicks(BaseLockout.Ticks * (1L << doublings));
        return lockout < MaxLockout ? lockout : MaxLockout;
    }

    private static string HashIdentifier(string identifier)
    {
        string normalized = identifier.Trim().ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}