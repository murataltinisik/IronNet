using System.Security.Claims;
using System.Security.Cryptography;
using IronNet.Core.Exceptions;
using IronNet.Core.Impersonation;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Jwt;

public sealed class ImpersonationStart
{
    public string ActorId { get; init; } = string.Empty;
    public string TargetUserId { get; init; } = string.Empty;
    /// <summary>Why: a ticket number and a sentence. Required and audited.</summary>
    public string Reason { get; init; } = string.Empty;
    /// <summary>The claims the user's own login would get (id, roles, permissions…), as the application builds them.</summary>
    public IReadOnlyCollection<Claim> TargetClaims { get; init; } = [];
    /// <summary>Defaults to ImpersonationOptions.DefaultMinutes, at most MaxMinutes.</summary>
    public TimeSpan? Duration { get; init; }
}

public sealed record ImpersonationToken(string AccessToken, string SessionId, DateTimeOffset ExpiresAt);

/// <summary>
/// Lets an admin see the application as a user: a short-lived access token
/// for the user with the admin in the "act" claim. No refresh token is
/// issued. ImpersonationBehavior refuses ended sessions and
/// [DenyWhileImpersonating] requests and audits every command.
/// </summary>
public interface IImpersonationService
{
    Task<ImpersonationToken> StartAsync(ImpersonationStart start, CancellationToken cancellationToken = default);
    /// <summary>Ends the session now; its token is refused from the next request.</summary>
    Task<bool> EndAsync(string sessionId, CancellationToken cancellationToken = default);
}

public sealed class ImpersonationService(
    IJwtService jwt,
    ICacheService cache,
    IOptions<ImpersonationOptions> options,
    ICurrentUserService? currentUser = null,
    IImpersonationAuditSink? audit = null,
    TimeProvider? clock = null,
    ILogger<ImpersonationService>? logger = null) : IImpersonationService
{
    private sealed record Session(string ActorId, string TargetUserId, DateTimeOffset ExpiresAt);

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public static string SessionKey(string sessionId) => $"Impersonation:{sessionId}";
    public static string EndedKey(string sessionId) => $"Impersonation:{sessionId}:ended";

    public async Task<ImpersonationToken> StartAsync(ImpersonationStart start, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(start.ActorId) || string.IsNullOrWhiteSpace(start.TargetUserId))
            throw new ArgumentException("Actor and target are required.");
        if (start.ActorId == start.TargetUserId)
            throw new ForbiddenException("You cannot impersonate yourself.");
        // No chains: the audit must always name the real person.
        if (currentUser?.IsImpersonated == true)
            throw new ForbiddenException("End the current impersonation first.");
        if (currentUser?.UserId is { } caller && caller != start.ActorId)
            throw new ForbiddenException("Impersonation must be started by the signed-in admin.");
        if ((start.Reason?.Trim().Length ?? 0) < Math.Max(1, settings.MinimumReasonLength))
            throw new ForbiddenException("A reason is required to impersonate a user.");
        if (start.TargetClaims.Any(c => c.Type is ImpersonationClaims.Actor or ImpersonationClaims.Session))
            throw new ArgumentException("Target claims must not contain impersonation claims.");
        if (start.TargetClaims.Any(c => c.Type is ClaimTypes.Role or "role" && settings.ProtectedRoles.Contains(c.Value, StringComparer.OrdinalIgnoreCase)))
            throw new ForbiddenException("This user cannot be impersonated.");

        var duration = start.Duration ?? TimeSpan.FromMinutes(settings.DefaultMinutes);
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromMinutes(settings.MaxMinutes))
            duration = TimeSpan.FromMinutes(settings.MaxMinutes);

        string sessionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var now = _clock.GetUtcNow();
        var expires = now + duration;

        var claims = start.TargetClaims
            // A two-factor claim would let the admin pass [RequireTwoFactor] in the user's name.
            .Where(c => c.Type is not ("amr" or "fid"))
            .Append(new Claim(ImpersonationClaims.Actor, start.ActorId))
            .Append(new Claim(ImpersonationClaims.Session, sessionId));

        await cache.SetAsync(SessionKey(sessionId), new Session(start.ActorId, start.TargetUserId, expires), duration, cancellationToken);
        await WriteAsync(new ImpersonationEvent(ImpersonationEventKind.Started, sessionId, start.ActorId, start.TargetUserId, now, start.Reason!.Trim()), cancellationToken);

        return new ImpersonationToken(jwt.GenerateToken(claims, duration), sessionId, expires);
    }

    public async Task<bool> EndAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var session = await cache.GetAsync<Session>(SessionKey(sessionId), cancellationToken);
        if (session is null) return false;

        var left = session.ExpiresAt - _clock.GetUtcNow();
        await cache.SetAsync(EndedKey(sessionId), true, left > TimeSpan.Zero ? left : TimeSpan.FromMinutes(1), cancellationToken);
        await cache.RemoveAsync(SessionKey(sessionId), cancellationToken);
        await WriteAsync(new ImpersonationEvent(ImpersonationEventKind.Ended, sessionId, session.ActorId, session.TargetUserId, _clock.GetUtcNow()), cancellationToken);
        return true;
    }

    private async Task WriteAsync(ImpersonationEvent entry, CancellationToken cancellationToken)
    {
        _logger.LogWarning("Impersonation {Kind}: {ActorId} as {TargetUserId} (session {SessionId}) {Reason}",
            entry.Kind, entry.ActorId, entry.TargetUserId, entry.SessionId, entry.Reason);
        if (audit is not null) await audit.WriteAsync(entry, cancellationToken);
    }
}
