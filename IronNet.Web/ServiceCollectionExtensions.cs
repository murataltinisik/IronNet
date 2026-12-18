using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using IronNet.Web.Cookie;
using IronNet.Web.Header;
using IronNet.Web.Ip;
using IronNet.Web.Options;
using IronNet.Web.User;
using IronNet.Web.UserAgent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Web;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the HTTP-context services (IP, cookies, headers, user agent,
    /// current user, API key context) with default options.
    /// </summary>
    public static void AddIronNetWeb(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddOptions<ForwardedHeadersTrust>();
        services.AddOptions<CookieSettings>();
        services.AddOptions<CurrentUserClaims>();

        services.AddScoped<IIpService, IpService>();
        services.AddScoped<ICookieService, CookieService>();
        services.AddScoped<IUserAgentService, UserAgentService>();
        services.AddScoped<IHttpHeaderService, HttpHeaderService>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IApiKeyContext, ApiKeyContext>();
    }

    /// <summary>
    /// Same as <see cref="AddIronNetWeb(IServiceCollection)"/>, and binds the
    /// options from configuration: "IronNet:Services:Proxy" (trusted proxies),
    /// "IronNet:Services:Cookie" and "IronNet:Services:Claims".
    /// </summary>
    public static void AddIronNetWeb(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetWeb();
        services.AddIronNetOptions<ForwardedHeadersTrust>(configuration, "IronNet:Services:Proxy");
        services.AddIronNetOptions<CookieSettings>(configuration, "IronNet:Services:Cookie");
        services.AddIronNetOptions<CurrentUserClaims>(configuration, "IronNet:Services:Claims");
    }
}
