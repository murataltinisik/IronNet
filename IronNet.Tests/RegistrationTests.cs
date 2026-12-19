using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;
using IronNet.Recaptcha;
using IronNet.Security;
using IronNet.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests;

/// <summary>
/// Services with more than one public constructor must still resolve from the
/// container: the default container refuses ambiguous constructors at runtime,
/// which the compiler cannot catch.
/// </summary>
public class RegistrationTests
{
    private static ServiceProvider Build(Action<IServiceCollection, IConfiguration> register)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:Storage:RootPath"] = Path.Combine(Path.GetTempPath(), "ironnet-reg-" + Guid.NewGuid().ToString("N")),
            ["IronNet:Services:Encryption:Key"] = Convert.ToBase64String(new byte[32]),
            ["IronNet:Services:Recaptcha:SecretKey"] = "secret",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICacheService, IronNet.Caching.Memory.MemoryCacheService>();
        services.AddSingleton<ILocalizationService>(new IronNet.Testing.TestLocalization());
        register(services, configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact]
    public void StorageResolves()
    {
        using var provider = Build((s, c) => s.AddIronNetStorage(c));
        using var scope = provider.CreateScope();
        Assert.IsType<StorageService>(scope.ServiceProvider.GetRequiredService<IStorageService>());
    }

    [Fact]
    public void TwoFactorResolves()
    {
        using var provider = Build((s, c) => s.AddIronNetSecurity(c));
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITwoFactorService>());
    }

    [Fact]
    public void RecaptchaResolves()
    {
        using var provider = Build((s, c) => s.AddIronNetRecaptcha(c));
        Assert.IsType<RecaptchaService>(provider.GetRequiredService<IRecaptchaService>());
    }
}
