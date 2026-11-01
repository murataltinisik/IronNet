using IronNet.Core.Interfaces;
using IronNet.Web.Cookie;
using IronNet.Web.Header;
using IronNet.Web.Ip;
using IronNet.Web.User;
using IronNet.Web.UserAgent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Web;

/// <summary>
/// Provides extension methods for registering IronNet's web-context-dependent
/// services (e.g. cookies) with the dependency injection container. These
/// services require an active HTTP request and are only usable within a
/// web application pipeline.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="CookieService"/> along with the
    /// <see cref="IHttpContextAccessor"/> it depends on to access the
    /// current request/response.
    /// </summary>
    public static void AddIronNetWeb(this IServiceCollection services)
    {
        // Required for accessing the current HttpContext outside of a
        // controller (e.g. from a service constructor). Safe to call
        // multiple times — internally registered only once.
        services.AddHttpContextAccessor();

        services.AddScoped<IIpService, IpService>();
        services.AddScoped<ICookieService, CookieService>();
        services.AddScoped<IUserAgentService, UserAgentService>();
        services.AddScoped<IHttpHeaderService, HttpHeaderService>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
    }
}