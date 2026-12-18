using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.DataExchange;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IDataExporter"/> and <see cref="IDataImporter"/>.
    /// Settings come from "IronNet:Services:DataExchange" (delimiter, limits,
    /// formula escaping); without a configuration the defaults apply.
    /// </summary>
    public static IServiceCollection AddIronNetDataExchange(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null)
            services.AddIronNetOptions<DataExchangeOptions>(configuration, "IronNet:Services:DataExchange");
        else
            services.AddOptions<DataExchangeOptions>();

        // Stateless: one instance serves every request.
        services.TryAddSingleton<IDataExporter, DataExporter>();
        services.TryAddSingleton<IDataImporter, DataImporter>();
        return services;
    }
}
