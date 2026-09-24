using IronNet.Core.Interfaces;
using IronNet.Middleware.Common;
using IronNet.Middleware.Services;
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
        services.Configure<ExceptionHandlingOptions>(configuration.GetSection("IronNet:Services:ExceptionHandling"));
        
        // Registers the cache-backed maintenance mode control service,
        // used both by MaintenanceModeMiddleware (to check status) and
        // by the consuming application's own commands (to enable/disable
        // maintenance mode).
        services.AddScoped<IMaintenanceModeService, MaintenanceModeService>();
    }
}