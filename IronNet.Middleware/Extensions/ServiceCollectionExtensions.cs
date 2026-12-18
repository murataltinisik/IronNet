using IronNet.Core.Interfaces;
using IronNet.Middleware.Common;
using IronNet.Middleware.Services;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Middleware.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Options and services the IronNet middleware need. Sections:
    /// "IronNet:Services:ExceptionHandling", "MaintenanceMode",
    /// "SecurityHeaders" and "Proxy" (trusted reverse proxies).
    /// </summary>
    public static void AddIronNetMiddleware(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ExceptionHandlingOptions>(configuration.GetSection("IronNet:Services:ExceptionHandling"));
        services.Configure<MaintenanceModeOptions>(configuration.GetSection("IronNet:Services:MaintenanceMode"));
        services.Configure<SecurityHeadersOptions>(configuration.GetSection("IronNet:Services:SecurityHeaders"));
        services.Configure<ForwardedHeadersTrust>(configuration.GetSection("IronNet:Services:Proxy"));

        services.AddMemoryCache();
        services.AddScoped<IMaintenanceModeService, MaintenanceModeService>();

        // Do not advertise the server software in every response.
        services.Configure<KestrelServerOptions>(options => options.AddServerHeader = false);
    }
}
