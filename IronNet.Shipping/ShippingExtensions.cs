using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Shipping;

/// <summary>Adds carriers: <c>services.AddIronNetShipping(configuration).AddYurtici().AddMng();</c></summary>
public sealed class ShippingBuilder(IServiceCollection services, IConfiguration? configuration)
{
    public IServiceCollection Services { get; } = services;

    public ShippingBuilder AddYurtici() => Add<YurticiCargoProvider, YurticiOptions>("yurtici", "Yurtici");
    public ShippingBuilder AddAras() => Add<ArasCargoProvider, ArasOptions>("aras", "Aras");
    public ShippingBuilder AddMng() => Add<MngCargoProvider, MngOptions>("mng", "Mng");
    public ShippingBuilder AddSurat() => Add<SuratCargoProvider, SuratOptions>("surat", "Surat");

    /// <summary>An <see cref="InMemoryCargoProvider"/> named "memory" for development and tests.</summary>
    public ShippingBuilder AddInMemory()
    {
        Services.TryAddSingleton<InMemoryCargoProvider>();
        Services.AddKeyedSingleton<ICargoProvider>("memory", (sp, _) => sp.GetRequiredService<InMemoryCargoProvider>());
        Services.Configure<CargoRegistry>(r => r.Names.Add("memory"));
        return this;
    }

    private ShippingBuilder Add<TProvider, TOptions>(string name, string section) where TProvider : class, ICargoProvider where TOptions : class
    {
        Services.AddIronNetOptions<TOptions>(configuration, "IronNet:Services:Shipping:" + section);
        Services.AddHttpClient("cargo-" + name).ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(30));
        Services.AddKeyedTransient<ICargoProvider>(name, (sp, _) => ActivatorUtilities.CreateInstance<TProvider>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("cargo-" + name)));
        Services.Configure<CargoRegistry>(r => r.Names.Add(name));
        return this;
    }
}

internal sealed class CargoRegistry
{
    public List<string> Names { get; } = [];
}

internal sealed class CargoProviders(IServiceProvider services, IOptions<CargoRegistry> registry) : ICargoProviders
{
    public IReadOnlyCollection<string> Names => registry.Value.Names;

    public ICargoProvider Get(string name)
    {
        string? registered = Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No cargo carrier named '{name}' is registered.");
        return services.GetRequiredKeyedService<ICargoProvider>(registered);
    }
}

public static class ShippingExtensions
{
    public static ShippingBuilder AddIronNetShipping(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddScoped<ICargoProviders, CargoProviders>();
        return new ShippingBuilder(services, configuration);
    }
}
