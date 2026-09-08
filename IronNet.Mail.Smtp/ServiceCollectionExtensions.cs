using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Mail.Smtp;

/// <summary>
/// Provides extension methods for registering IronNet's SMTP mail service
/// with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="SmtpMailService"/> along with its configuration,
    /// bound from the consuming application's configuration.
    /// </summary>
    public static void AddIronNetSmtpMail(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SmtpOptions>(configuration.GetSection("IronNet:Services:Mail"));

        // A new SmtpClient connection is opened and torn down per send,
        // so there is no shared state to justify a longer lifetime.
        services.AddScoped<IMailService, SmtpMailService>();
    }
}