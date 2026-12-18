using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Enforces [AllowAnonymousRequest], [AllowApiKey], [RequireRole] and
/// [RequirePermission]. Every other request requires an authenticated user.
/// [AllowApiKey] skips the user checks only when the application verified a
/// key for this request (IApiKeyContext); without a verified key the normal
/// checks apply, so a missing verifier closes the endpoint instead of opening it.
/// </summary>
public class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly ILocalizationService _localizationService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IApiKeyContext _apiKeyContext;

    public AuthorizationBehavior(ILocalizationService localizationService, ICurrentUserService currentUserService, IApiKeyContext apiKeyContext)
    {
        _localizationService = localizationService;
        _currentUserService = currentUserService;
        _apiKeyContext = apiKeyContext;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        bool isAnonymousAllowed = typeof(TRequest)
            .GetCustomAttributes(typeof(AllowAnonymousRequestAttribute), inherit: true)
            .Any();

        bool allowsApiKey = typeof(TRequest)
            .GetCustomAttributes(typeof(AllowApiKeyAttribute), inherit: true)
            .Any();
        
        if (isAnonymousAllowed || (allowsApiKey && _apiKeyContext.IsAuthenticated))
        {
            return await next(cancellationToken);
        }
        
        if (!_currentUserService.IsAuthenticated)
            throw new UnauthenticatedException(_localizationService.Translate("Exceptions.User.Unauthenticated"));

        var requireRoleAttribute = typeof(TRequest)
            .GetCustomAttributes(typeof(RequireRoleAttribute), true)
            .Cast<RequireRoleAttribute>()
            .FirstOrDefault();

        var requirePermissionAttribute = typeof(TRequest)
            .GetCustomAttributes(typeof(RequirePermissionAttribute), true)
            .Cast<RequirePermissionAttribute>()
            .FirstOrDefault();

        if (requireRoleAttribute is null && requirePermissionAttribute is null)
        {
            return await next(cancellationToken);
        }

        // Checked separately so the resulting error clearly states which
        // requirement (role vs. permission) the user failed to meet.
        if (requireRoleAttribute is not null && !requireRoleAttribute.Roles.Any(_currentUserService.IsInRole))
        {
            throw new ForbiddenException(
                _localizationService.Translate("Exceptions.User.ForbiddenRole"));
        }

        if (requirePermissionAttribute is not null && !requirePermissionAttribute.Permissions.Any(_currentUserService.HasPermission))
        {
            throw new ForbiddenException(
                _localizationService.Translate("Exceptions.User.ForbiddenPermission"));
        }

        return await next(cancellationToken);
    }
}