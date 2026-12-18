using IronNet.Core.Messaging;
using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Messaging;

public static class MessagingExtensions
{
    public static IServiceCollection AddIronNetNetgsm(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<NetgsmOptions>(configuration, "IronNet:Services:Sms:Netgsm");
        services.AddHttpClient<ISmsSender, NetgsmSmsSender>(Timeout);
        return services;
    }

    public static IServiceCollection AddIronNetIletiMerkezi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<IletiMerkeziOptions>(configuration, "IronNet:Services:Sms:IletiMerkezi");
        services.AddHttpClient<ISmsSender, IletiMerkeziSmsSender>(Timeout);
        return services;
    }

    public static IServiceCollection AddIronNetTwilio(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<TwilioOptions>(configuration, "IronNet:Services:Sms:Twilio");
        services.AddHttpClient<ISmsSender, TwilioSmsSender>(Timeout);
        return services;
    }

    /// <summary>Firebase Cloud Messaging. One sender per application: it caches the OAuth token.</summary>
    public static IServiceCollection AddIronNetFcm(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<FcmOptions>(configuration, "IronNet:Services:Push:Fcm");
        services.AddHttpClient(nameof(FcmPushSender), Timeout);
        services.AddSingleton<IPushSender>(sp => new FcmPushSender(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<FcmOptions>>(),
            sp.GetService<TimeProvider>()));
        return services;
    }

    private static void Timeout(HttpClient client) => client.Timeout = TimeSpan.FromSeconds(15);
}
