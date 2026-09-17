using IronNet.Middleware.Common;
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
    }
}