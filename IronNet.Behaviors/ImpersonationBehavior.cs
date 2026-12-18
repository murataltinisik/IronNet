using IronNet.Core.Exceptions;
using IronNet.Core.Impersonation;
using IronNet.Core.Interfaces;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors;

/// <summary>
/// Requests made with an impersonation token: refused once the session was
/// ended, refused for [DenyWhileImpersonating] requests (and every command in
/// read-only mode), and audited when they change something.
/// </summary>
public class ImpersonationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private static readonly bool Denied = typeof(TRequest).IsDefined(typeof(DenyWhileImpersonatingAttribute), inherit: true);
    private static readonly bool IsCommand = typeof(TRequest).GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>))
                                             || typeof(IRequest).IsAssignableFrom(typeof(TRequest));

    private readonly ICurrentUserService _user;
    private readonly ICacheService _cache;
    private readonly ILocalizationService _localization;
    private readonly ImpersonationOptions _options;
    private readonly IImpersonationAuditSink? _audit;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;

    public ImpersonationBehavior(ICurrentUserService user, ICacheService cache, ILocalizationService localization)
        : this(user, cache, localization, Microsoft.Extensions.Options.Options.Create(new ImpersonationOptions()), null, null, null) { }

    public ImpersonationBehavior(ICurrentUserService user, ICacheService cache, ILocalizationService localization,
        IOptions<ImpersonationOptions> options, IImpersonationAuditSink? audit = null, TimeProvider? clock = null,
        ILogger<ImpersonationBehavior<TRequest, TResponse>>? logger = null)
    {
        _user = user;
        _cache = cache;
        _localization = localization;
        _options = options.Value;
        _audit = audit;
        _clock = clock ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        string? actor = _user.ImpersonatorId;
        if (actor is null) return await next(cancellationToken);

        string? session = _user.GetClaim(ImpersonationClaims.Session);
        if (string.IsNullOrEmpty(session) || await _cache.HasAsync($"Impersonation:{session}:ended", cancellationToken))
            throw new UnauthenticatedException(_localization.Translate("Exceptions.User.Unauthenticated"));

        if (Denied || _options.ReadOnly && IsCommand)
        {
            await AuditAsync(ImpersonationEventKind.Denied, session, actor, cancellationToken);
            throw new ForbiddenException(_localization.Translate("Exceptions.User.ForbiddenPermission"));
        }

        if (IsCommand) await AuditAsync(ImpersonationEventKind.Request, session, actor, cancellationToken);
        return await next(cancellationToken);
    }

    private async Task AuditAsync(ImpersonationEventKind kind, string session, string actor, CancellationToken cancellationToken)
    {
        var entry = new ImpersonationEvent(kind, session, actor, _user.UserId ?? "", _clock.GetUtcNow(), Request: typeof(TRequest).Name);
        _logger.LogWarning("Impersonation {Kind}: {ActorId} as {TargetUserId} ran {Request}", kind, actor, entry.TargetUserId, entry.Request);
        if (_audit is not null) await _audit.WriteAsync(entry, cancellationToken);
    }
}
