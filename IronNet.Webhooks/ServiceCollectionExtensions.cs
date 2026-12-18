using IronNet.Core.Options;
using IronNet.Core.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Webhooks;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IWebhookSender"/> with an SSRF-safe HttpClient and the
    /// handler of queued deliveries. Options: "IronNet:Services:Webhooks".
    /// </summary>
    public static IServiceCollection AddIronNetWebhooks(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null)
            services.AddIronNetOptions<WebhookOptions>(configuration, "IronNet:Services:Webhooks");
        else
            services.AddOptions<WebhookOptions>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(WebhookSender.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => WebhookSender.CreateHandler(sp.GetRequiredService<IOptions<WebhookOptions>>().Value));

        services.TryAddScoped<WebhookSender>();
        services.TryAddScoped<IWebhookSender>(sp => sp.GetRequiredService<WebhookSender>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IBackgroundJobHandler<DeliverWebhookJob>, DeliverWebhookJobHandler>());
        return services;
    }
}
