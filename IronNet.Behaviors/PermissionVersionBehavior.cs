using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Rejects (401) a token issued before the user's roles or permissions
/// changed, so the client renews it and the change applies at once instead of
/// when the token expires. Only tokens with a "pv" claim are checked; tokens
/// issued without one keep working until they expire. Costs two cache reads
/// per authenticated request.
/// </summary>
public class PermissionVersionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    public const string ClaimType = "pv";

    private readonly ICurrentUserService _currentUser;
    private readonly IPermissionVersionService _versions;
    private readonly ILocalizationService _localization;

    public PermissionVersionBehavior(ICurrentUserService currentUser, IPermissionVersionService versions, ILocalizationService localization)
    {
        _currentUser = currentUser;
        _versions = versions;
        _localization = localization;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (_currentUser is { IsAuthenticated: true, UserId: { } userId }
            && _currentUser.GetClaim(ClaimType) is { } tokenVersion
            && tokenVersion != await _versions.GetVersionAsync(userId, cancellationToken))
        {
            throw new UnauthenticatedException(_localization.Translate("Exceptions.User.PermissionsChanged"));
        }

        return await next(cancellationToken);
    }
}
