using Microsoft.Extensions.Configuration;

namespace IronNet.Secrets.Vault;

public static class VaultExtensions
{
    /// <summary>
    /// Adds Vault KV v2 secrets to the configuration. Settings come from "IronNet:Vault" in the configuration
    /// added so far (appsettings, environment variables), then <paramref name="configure"/>. Call it after
    /// those sources, before the services read their options.
    /// </summary>
    public static IConfigurationManager AddIronNetVault(this IConfigurationManager configuration, Action<VaultOptions>? configure = null)
    {
        var options = new VaultOptions();
        configuration.GetSection("IronNet:Vault").Bind(options);
        configure?.Invoke(options);
        return configuration.AddIronNetVault(options);
    }

    public static T AddIronNetVault<T>(this T builder, VaultOptions options) where T : IConfigurationBuilder
    {
        if (options.Secrets.Count == 0) throw new InvalidOperationException("Vault: list at least one secret in IronNet:Vault:Secrets.");
        builder.Add(new VaultConfigurationSource(options));
        return builder;
    }
}
