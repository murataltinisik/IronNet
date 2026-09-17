using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Ssh;

/// <summary>
/// Provides extension methods for registering IronNet's SSH command
/// execution service with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="SshService"/>. Unlike most other IronNet
    /// services, this one requires no configuration section — connection
    /// details (host, credentials, port) are supplied by the caller at
    /// the point of use rather than fixed in appsettings.json.
    /// </summary>
    public static void AddIronNetSsh(this IServiceCollection services)
    {
        // Stateless — holds no per-connection state of its own, since
        // each call opens its own SshClient/session, so a single shared
        // instance is safe.
        services.AddScoped<ISshService, SshService>();
    }
}