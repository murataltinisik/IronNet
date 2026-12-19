using IronNet.Core.Options;
using IronNet.Core.Interfaces;
using IronNet.Security.Encryption;
using IronNet.Security.Hashing;
using IronNet.Security.Totp;
using IronNet.Security.TwoFactor;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Security;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers hashing (Argon2id), encryption (AES-GCM) and TOTP.
    /// Options: "IronNet:Services:Encryption", "IronNet:Services:Hashing".
    /// </summary>
    public static void AddIronNetSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<EncryptionOptions>(configuration, "IronNet:Services:Encryption");
        services.AddIronNetOptions<HashingOptions>(configuration, "IronNet:Services:Hashing");
        services.AddSingleton<IHashService, HashService>();
        services.AddSingleton<IEncryptionService, EncryptionService>();
        services.AddSingleton<IBlindIndexer, BlindIndexer>();
        services.AddSingleton<ITotpService, TotpService>();
        // Scoped: it uses ICacheService, whose lifetime the caching package decides.
        // A factory: TwoFactorService has two public constructors, which the
        // container reports as ambiguous; this also honours a registered TimeProvider.
        services.AddScoped<ITwoFactorService>(sp => new TwoFactorService(
            sp.GetRequiredService<ITotpService>(), sp.GetRequiredService<IEncryptionService>(),
            sp.GetService<IronNet.Core.Interfaces.ICacheService>(), sp.GetService<TimeProvider>() ?? TimeProvider.System));
    }
}
