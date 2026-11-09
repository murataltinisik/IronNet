using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Web.User;

/// <summary>
/// Provides access to the current request's authenticated user via
/// <see cref="IHttpContextAccessor"/>, reading claims populated by
/// ASP.NET Core's authentication middleware (e.g. from a validated JWT).
/// </summary>
public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated =>
        _httpContextAccessor.HttpContext?.User?.Identity?.IsAuthenticated ?? false;

    public string? UserId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    public string? FamilyId => _httpContextAccessor.HttpContext?.User.FindFirst("fid")?.Value;
    
    public bool IsInRole(string role)
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return user is not null && user.IsInRole(role);
    }

    public bool HasPermission(string permission)
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return user is not null && user.HasClaim(c => c.Type == "permission" && c.Value == permission);
    }
    
    public IReadOnlyCollection<string> Roles =>
        _httpContextAccessor.HttpContext?.User?
            .FindAll(System.Security.Claims.ClaimTypes.Role)
            .Select(c => c.Value)
            .ToList() ?? [];

    public IReadOnlyCollection<string> Permissions =>
        _httpContextAccessor.HttpContext?.User?
            .FindAll("permission")
            .Select(c => c.Value)
            .ToList() ?? [];
}