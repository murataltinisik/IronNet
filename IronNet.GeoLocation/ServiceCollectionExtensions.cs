using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.GeoLocation;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers IGeoLocationService with default options (free ip-api.com endpoint).</summary>
    public static void AddIronNetGeoLocation(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddOptions<GeoLocationOptions>();
        services.AddHttpClient<IGeoLocationService, GeoLocationService>();
    }

    /// <summary>Same, with options from "IronNet:Services:GeoLocation" (e.g. a Pro ApiKey for HTTPS).</summary>
    public static void AddIronNetGeoLocation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetGeoLocation();
        services.AddIronNetOptions<GeoLocationOptions>(configuration, "IronNet:Services:GeoLocation");
    }
}
