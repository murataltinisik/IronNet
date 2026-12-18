using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Storage;

/// <summary>
/// Provides extension methods for registering IronNet's local storage
/// service with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="StorageService"/> along with its configuration,
    /// bound from the consuming application's configuration.
    /// </summary>
    public static void AddIronNetStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<StorageOptions>(configuration, "IronNet:Services:Storage");

        // Stateless aside from the configured root path, which is resolved
        // once at startup — scoped lifetime is used for consistency with
        // the framework's other I/O-bound services.
        services.AddScoped<IStorageService, StorageService>();
    }

    /// <summary>
    /// Scans every upload with clamd ("IronNet:Services:ClamAv": Host, Port,
    /// TimeoutSeconds, FailOpen). Infected files are deleted and refused.
    /// </summary>
    public static void AddIronNetClamAv(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<ClamAvOptions>(configuration, "IronNet:Services:ClamAv");
        services.AddSingleton<IronNet.Core.Storage.IFileScanner, ClamAvScanner>();
    }
}
