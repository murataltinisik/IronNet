using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.GeoLocation;

/// <summary>
/// Provides extension methods for registering IronNet's IP-based
/// geolocation service with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="GeoLocationService"/> along with the HttpClient
    /// it uses to call the ip-api.com lookup service.
    /// </summary>
    public static void AddIronNetGeoLocation(this IServiceCollection services)
    {
        services.AddHttpClient<IGeoLocationService, GeoLocationService>(client =>
        {
            client.BaseAddress = new Uri("http://ip-api.com");
        });
    }
}