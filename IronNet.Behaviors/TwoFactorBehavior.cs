using System.Reflection;
using IronNet.Behaviors.Options;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors;

/// <summary>
/// Enforces a second factor: for [RequireTwoFactor] requests, and for every
/// request of users in TwoFactor:RequiredForRoles. Answers 403 with
/// "Exceptions.User.TwoFactorRequired" so the client can send the user to
/// the 2FA step or setup.
/// </summary>
public class TwoFactorBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private static readonly bool Required = typeof(TRequest).GetCustomAttribute<RequireTwoFactorAttribute>(inherit: true) is not null;
    private static readonly bool Exempt =
        typeof(TRequest).GetCustomAttribute<AllowWithoutTwoFactorAttribute>(inherit: true) is not null
        || typeof(TRequest).GetCustomAttribute<AllowAnonymousRequestAttribute>(inherit: true) is not null;

    private readonly ICurrentUserService _currentUser;
    private readonly ILocalizationService _localization;
    private readonly TwoFactorOptions _options;

    public TwoFactorBehavior(ICurrentUserService currentUser, ILocalizationService localization, IOptions<TwoFactorOptions> options)
    {
        _currentUser = currentUser;
        _localization = localization;
        _options = options.Value;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (_currentUser.IsAuthenticated && !_currentUser.IsTwoFactorAuthenticated)
        {
            bool byRole = !Exempt && _options.RequiredForRoles.Any(_currentUser.IsInRole);
            if (Required || byRole)
                throw new ForbiddenException(_localization.Translate("Exceptions.User.TwoFactorRequired"));
        }

        return await next(cancellationToken);
    }
}
