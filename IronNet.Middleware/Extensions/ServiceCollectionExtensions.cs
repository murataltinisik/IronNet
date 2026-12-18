using IronNet.Core.Options;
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
    /// "SecurityHeaders", "ETag" and "Proxy" (trusted reverse proxies).
    /// </summary>
    public static void AddIronNetMiddleware(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<ExceptionHandlingOptions>(configuration, "IronNet:Services:ExceptionHandling");
        services.AddIronNetOptions<MaintenanceModeOptions>(configuration, "IronNet:Services:MaintenanceMode");
        services.AddIronNetOptions<SecurityHeadersOptions>(configuration, "IronNet:Services:SecurityHeaders");
        services.AddIronNetOptions<ForwardedHeadersTrust>(configuration, "IronNet:Services:Proxy");
        services.AddIronNetOptions<ETagOptions>(configuration, "IronNet:Services:ETag");

        services.AddMemoryCache();
        services.AddScoped<IMaintenanceModeService, MaintenanceModeService>();

        // Do not advertise the server software in every response.
        services.Configure<KestrelServerOptions>(options => options.AddServerHeader = false);
    }
}
