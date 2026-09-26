using IronNet.Core.Interfaces;
using IronNet.Security.Encryption;
using IronNet.Security.Hashing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Security;

/// <summary>
/// Provides extension methods for registering IronNet's security services
/// (hashing and encryption) with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all security services provided by this package.
    /// </summary>
    public static void AddIronNetSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        // EncryptionService requires a configured key, so its options must
        // be bound from the consuming application's configuration before
        // the service itself can be resolved.
        services.Configure<EncryptionOptions>(configuration.GetSection("IronNet:Services:Encryption"));

        // Both services are stateless — Encrypt/Decrypt and Hash/Verify
        // hold no per-request state, so a singleton lifetime avoids
        // unnecessary re-instantiation on every request.
        services.AddSingleton<IHashService, HashService>();
        services.AddSingleton<IEncryptionService, EncryptionService>();
    }
}