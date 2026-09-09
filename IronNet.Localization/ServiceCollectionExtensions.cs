using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Localization;

public static class ServiceCollectionExtensions
{
    public static void AddIronNetLocalization(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LocalizationOptions>(configuration.GetSection("IronNet:Services:Localization"));

        // Cached per-language dictionaries make this safe to share across
        // requests without per-request state.
        services.AddSingleton<ILocalizationService, LocalizationService>();
    }
}