using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.EInvoice.Integrators;

/// <summary>
/// Registers one integrator as the IEInvoiceProvider behind IEInvoiceService, with its options from
/// "IronNet:Services:EInvoice:{Izibiz|Uyumsoft|Elogo|Sovos}".
/// </summary>
public static class EInvoiceIntegratorExtensions
{
    public static IServiceCollection AddIzibizEInvoice(this IServiceCollection services, IConfiguration? configuration = null)
        => Add<IzibizEInvoiceProvider, IzibizOptions>(services, configuration, "Izibiz");

    public static IServiceCollection AddUyumsoftEInvoice(this IServiceCollection services, IConfiguration? configuration = null)
        => Add<UyumsoftEInvoiceProvider, UyumsoftOptions>(services, configuration, "Uyumsoft");

    public static IServiceCollection AddElogoEInvoice(this IServiceCollection services, IConfiguration? configuration = null)
        => Add<ElogoEInvoiceProvider, ElogoOptions>(services, configuration, "Elogo");

    public static IServiceCollection AddSovosEInvoice(this IServiceCollection services, IConfiguration? configuration = null)
        => Add<SovosEInvoiceProvider, SovosOptions>(services, configuration, "Sovos");

    private static IServiceCollection Add<TProvider, TOptions>(IServiceCollection services, IConfiguration? configuration, string section)
        where TProvider : class, IEInvoiceProvider where TOptions : class
    {
        services.AddIronNetOptions<TOptions>(configuration, "IronNet:Services:EInvoice:" + section);
        string client = "einvoice-" + section.ToLowerInvariant();
        // Large invoices and slow signing: integrators can take a while to answer.
        services.AddHttpClient(client).ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(100));
        services.Replace(ServiceDescriptor.Transient<IEInvoiceProvider>(sp => ActivatorUtilities.CreateInstance<TProvider>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(client))));
        services.AddIronNetEInvoice();
        return services;
    }
}
