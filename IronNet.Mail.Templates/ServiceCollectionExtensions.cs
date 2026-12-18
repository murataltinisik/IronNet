using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Mail.Templates;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="ITemplatedMailService"/> and the handler of queued
    /// mails. Needs an IMailService (AddIronNetSmtpMail); QueueAsync also
    /// needs AddIronNetBackgroundJobs. Options: "IronNet:Services:MailTemplates".
    /// </summary>
    public static IServiceCollection AddIronNetMailTemplates(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null)
            services.AddIronNetOptions<MailTemplateOptions>(configuration, "IronNet:Services:MailTemplates");
        else
            services.AddOptions<MailTemplateOptions>();

        services.TryAddScoped<ITemplatedMailService, TemplatedMailService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IBackgroundJobHandler<SendTemplatedMailJob>, SendTemplatedMailJobHandler>());
        return services;
    }
}
