using IronNet.Core.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using IronNet.Behaviors.Options;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Security;
using MediatR;
using Microsoft.Extensions.Options;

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
    // Limits come from BruteForceOptions ("IronNet:Behaviors:BruteForce").
    private readonly int MaxAttempts;
    private readonly TimeSpan BaseLockout;
    private readonly TimeSpan MaxLockout;
    private readonly TimeSpan AttemptWindow;

    private readonly ICacheService _cacheService;
    private readonly ILocalizationService _localizationService;

    public BruteForceProtectionBehavior(ICacheService cacheService, ILocalizationService localizationService)
        : this(cacheService, localizationService, Microsoft.Extensions.Options.Options.Create(new BruteForceOptions())) { }

    public BruteForceProtectionBehavior(ICacheService cacheService, ILocalizationService localizationService, IOptions<BruteForceOptions> options)
    {
        _cacheService = cacheService;
        _localizationService = localizationService;

        var settings = options.Value;
        MaxAttempts = Math.Max(1, settings.MaxAttempts);
        BaseLockout = TimeSpan.FromMinutes(Math.Max(1, settings.BaseLockoutMinutes));
        MaxLockout = TimeSpan.FromMinutes(Math.Max(settings.BaseLockoutMinutes, settings.MaxLockoutMinutes));
        // Never shorter than twice the longest lockout, or the counter would
        // expire during a lockout and the escalation would reset.
        AttemptWindow = TimeSpan.FromMinutes(Math.Max(settings.AttemptWindowMinutes, settings.MaxLockoutMinutes * 2));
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
        {
            IronNetTelemetry.Refusals.Add(1, new KeyValuePair<string, object?>("reason", "brute_force"));
            throw new RateLimitExceededException(
                _localizationService.Translate("Exceptions.RateLimitExceeded", lockedUntil - now));
        }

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

    private TimeSpan CalculateLockout(long attempts)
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