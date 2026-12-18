using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Recaptcha;

/// <summary>
/// Provides extension methods for registering IronNet's reCAPTCHA
/// verification service with the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="RecaptchaService"/> along with its configuration
    /// and the HttpClient it uses to call Google's siteverify API.
    /// </summary>
    public static void AddIronNetRecaptcha(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<RecaptchaOptions>(configuration, "IronNet:Services:Recaptcha");

        // AddHttpClient<TInterface, TImplementation> registers both the
        // HttpClient and the service itself via IHttpClientFactory,
        // avoiding socket exhaustion from manually created HttpClient instances.
        services.AddHttpClient<IRecaptchaService, RecaptchaService>();
    }

    /// <summary>Cloudflare Turnstile as the IRecaptchaService behind [RequireRecaptcha].</summary>
    public static void AddIronNetTurnstile(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<TurnstileOptions>(configuration, "IronNet:Services:Turnstile");
        services.AddHttpClient<IRecaptchaService, TurnstileService>(c => c.Timeout = TimeSpan.FromSeconds(10));
    }

    /// <summary>hCaptcha as the IRecaptchaService behind [RequireRecaptcha].</summary>
    public static void AddIronNetHCaptcha(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<HCaptchaOptions>(configuration, "IronNet:Services:HCaptcha");
        services.AddHttpClient<IRecaptchaService, HCaptchaService>(c => c.Timeout = TimeSpan.FromSeconds(10));
    }
}