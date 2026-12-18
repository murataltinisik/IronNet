using System.Security.Claims;
using IronNet.Core.Interfaces;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Web.User;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly CurrentUserClaims _claims;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor, IOptions<CurrentUserClaims> claims)
    {
        _httpContextAccessor = httpContextAccessor;
        _claims = claims.Value;
    }

    private ClaimsPrincipal? User => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated ?? false;

    public string? UserId =>
        User?.FindFirst(_claims.UserId)?.Value ?? User?.FindFirst("sub")?.Value;

    public string? FamilyId => User?.FindFirst(_claims.FamilyId)?.Value;

    public bool IsInRole(string role)
        // IsInRole honours the identity's own RoleClaimType (e.g. "role" when inbound
        // claim mapping is off); the explicit claim check covers a configured type.
        => User is { } user && (user.IsInRole(role) || user.HasClaim(c => c.Type == _claims.Role && c.Value == role));

    public bool HasPermission(string permission)
        => User is { } user && user.HasClaim(c => c.Type == _claims.Permission && c.Value == permission);

    public IReadOnlyCollection<string> Roles =>
        User?.FindAll(_claims.Role).Select(c => c.Value).ToList() ?? [];

    public IReadOnlyCollection<string> Permissions =>
        User?.FindAll(_claims.Permission).Select(c => c.Value).ToList() ?? [];

    public string? GetClaim(string claimType) => User?.FindFirst(claimType)?.Value;

    // "amr" may appear once per method ("pwd", "mfa"); any second factor counts.
    public bool IsTwoFactorAuthenticated =>
        User?.FindAll(_claims.AuthenticationMethod).Any(c => _claims.TwoFactorMethods.Contains(c.Value, StringComparer.OrdinalIgnoreCase)) ?? false;
}
