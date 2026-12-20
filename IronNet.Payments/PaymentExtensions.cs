using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Payments;

/// <summary>Bound from "IronNet:Services:Payments".</summary>
public class PaymentOptions
{
    /// <summary>Name of the gateway IPaymentGateway resolves to ("iyzico", "paytr", "stripe"); the only one registered when empty.</summary>
    public string? Default { get; set; }
}

/// <summary>Adds gateways: <c>services.AddIronNetPayments(configuration).AddIyzico().AddStripe();</c></summary>
public sealed class PaymentBuilder(IServiceCollection services, IConfiguration? configuration)
{
    public IServiceCollection Services { get; } = services;

    public PaymentBuilder AddIyzico()
    {
        Add<IyzicoGateway, IyzicoOptions>("iyzico", "Iyzico");
        Services.AddKeyedTransient<ISubscriptionGateway>("iyzico", (sp, _) => new IyzicoSubscriptionGateway(Create<IyzicoGateway>(sp, "iyzico")));
        return this;
    }

    public PaymentBuilder AddPayTR() => Add<PayTRGateway, PayTROptions>("paytr", "PayTR");

    public PaymentBuilder AddStripe()
    {
        Add<StripeGateway, StripeOptions>("stripe", "Stripe");
        Services.AddKeyedTransient<ISubscriptionGateway>("stripe", (sp, _) => new StripeSubscriptionGateway(Create<StripeGateway>(sp, "stripe")));
        return this;
    }

    /// <summary><see cref="SubscriptionPayments"/> for paid plans (needs AddIronNetBilling for ISubscriptions).</summary>
    public PaymentBuilder AddSubscriptions()
    {
        Services.TryAddScoped<SubscriptionPayments>();
        return this;
    }

    private static T Create<T>(IServiceProvider sp, string name)
        => ActivatorUtilities.CreateInstance<T>(sp, sp.GetRequiredService<IHttpClientFactory>().CreateClient(name));

    private PaymentBuilder Add<TGateway, TOptions>(string name, string section)
        where TGateway : class, IPaymentGateway where TOptions : class
    {
        Services.AddIronNetOptions<TOptions>(configuration, "IronNet:Services:Payments:" + section);
        Services.AddHttpClient(name).ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(30));
        Services.AddKeyedTransient<IPaymentGateway>(name, (sp, _) => Create<TGateway>(sp, name));
        Services.Configure<PaymentRegistry>(r => r.Names.Add(name));
        return this;
    }
}

internal sealed class PaymentRegistry
{
    public List<string> Names { get; } = [];
}

internal sealed class PaymentGateways(IServiceProvider services, IOptions<PaymentRegistry> registry, IOptions<PaymentOptions> options) : IPaymentGateways
{
    public IReadOnlyCollection<string> Names => registry.Value.Names;

    public IPaymentGateway Default
    {
        get
        {
            string? name = options.Value.Default;
            if (string.IsNullOrEmpty(name))
            {
                if (Names.Count != 1)
                    throw new InvalidOperationException("Several payment gateways are registered; set IronNet:Services:Payments:Default.");
                name = Names.First();
            }
            return Get(name);
        }
    }

    public IPaymentGateway Get(string name)
    {
        string? registered = Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (registered is null) throw new InvalidOperationException($"No payment gateway named '{name}' is registered.");
        return services.GetRequiredKeyedService<IPaymentGateway>(registered);
    }
}

public static class PaymentExtensions
{
    public static PaymentBuilder AddIronNetPayments(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null) services.Configure<PaymentOptions>(configuration.GetSection("IronNet:Services:Payments"));
        else services.AddOptions<PaymentOptions>();
        services.TryAddScoped<IPaymentGateways, PaymentGateways>();
        services.TryAddScoped(sp => sp.GetRequiredService<IPaymentGateways>().Default);
        return new PaymentBuilder(services, configuration);
    }
}
