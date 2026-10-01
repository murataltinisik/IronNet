using IronNet.Core.Interfaces;
using IronNet.Middleware.Common;
using IronNet.Middleware.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Middleware.Extensions;

/// <summary>
/// Provides extension methods for registering IronNet's exception
/// handling middleware configuration with the dependency injection
/// container.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static void AddIronNetMiddleware(this IServiceCollection services, IConfiguration configuration)
    {
        // Configures ExceptionHandlingMiddleware — whether unhandled exceptions
        // trigger an alert email, and where/under what application name that
        // email is sent, bound from the consuming application's own configuration.
        services.Configure<ExceptionHandlingOptions>(configuration.GetSection("IronNet:Services:ExceptionHandling"));

        // Configures which roles are exempt from maintenance mode (e.g.
        // administrators who need to remain able to disable it once
        // enabled). Role names are entirely application-defined.
        services.Configure<MaintenanceModeOptions>(configuration.GetSection("IronNet:Services:MaintenanceMode"));

        // Registers the cache-backed maintenance mode control service,
        // used both by MaintenanceModeMiddleware (to check status) and
        // by the consuming application's own commands (to enable/disable
        // maintenance mode).
        services.AddScoped<IMaintenanceModeService, MaintenanceModeService>();
        
        // Kestrel adds "Server: Kestrel" to every response by default,
        // telling attackers the exact stack for free. Disabled here so
        // every IronNet app gets it without touching Program.cs.
        services.Configure<KestrelServerOptions>(options => options.AddServerHeader = false);
    }
}