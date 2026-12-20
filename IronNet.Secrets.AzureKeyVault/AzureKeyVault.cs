using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;

namespace IronNet.Secrets.AzureKeyVault;

/// <summary>Settings of the Key Vault source (section "IronNet:AzureKeyVault").</summary>
public sealed class AzureKeyVaultOptions
{
    /// <summary>https://{name}.vault.azure.net/</summary>
    public string? VaultUri { get; set; }

    /// <summary>
    /// Only secrets whose name starts with this are loaded, without it: with "orders-", the secret
    /// "orders-IronNet--Services--Jwt--Secret" becomes IronNet:Services:Jwt:Secret. Lets several applications
    /// (or environments) share one vault.
    /// </summary>
    public string? Prefix { get; set; }

    /// <summary>Reads the vault again this often (0: only at startup).</summary>
    public int ReloadIntervalSeconds { get; set; }

    /// <summary>Service principal; leave empty for DefaultAzureCredential (managed identity, az login, Visual Studio).</summary>
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>A user-assigned managed identity's client id.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>Your own credential, used instead of the settings above.</summary>
    public TokenCredential? Credential { get; set; }
}

/// <summary>Maps secret names to configuration keys: "--" is ":", and the application's prefix is removed.</summary>
public sealed class PrefixKeyVaultSecretManager(string? prefix) : KeyVaultSecretManager
{
    private readonly string _prefix = prefix ?? "";

    public override bool Load(SecretProperties secret)
        => secret.Enabled != false && secret.Name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase);

    public override string GetKey(KeyVaultSecret secret)
        => secret.Name[_prefix.Length..].Replace("--", ConfigurationPath.KeyDelimiter);
}

public static class AzureKeyVaultExtensions
{
    /// <summary>
    /// Adds Azure Key Vault secrets to the configuration. Settings come from "IronNet:AzureKeyVault" in the
    /// configuration added so far, then <paramref name="configure"/>. Without a VaultUri nothing is added, so
    /// development can run on user secrets.
    /// </summary>
    public static IConfigurationManager AddIronNetAzureKeyVault(this IConfigurationManager configuration, Action<AzureKeyVaultOptions>? configure = null)
    {
        var options = new AzureKeyVaultOptions();
        configuration.GetSection("IronNet:AzureKeyVault").Bind(options);
        configure?.Invoke(options);
        if (string.IsNullOrWhiteSpace(options.VaultUri)) return configuration;

        var client = new SecretClient(new Uri(options.VaultUri), Credential(options));
        configuration.AddAzureKeyVault(client, new AzureKeyVaultConfigurationOptions
        {
            Manager = new PrefixKeyVaultSecretManager(options.Prefix),
            ReloadInterval = options.ReloadIntervalSeconds > 0 ? TimeSpan.FromSeconds(options.ReloadIntervalSeconds) : null
        });
        return configuration;
    }

    internal static TokenCredential Credential(AzureKeyVaultOptions options)
    {
        if (options.Credential is not null) return options.Credential;
        if (!string.IsNullOrEmpty(options.ClientSecret))
        {
            if (string.IsNullOrEmpty(options.TenantId) || string.IsNullOrEmpty(options.ClientId))
                throw new InvalidOperationException("Azure Key Vault: ClientSecret needs TenantId and ClientId.");
            return new ClientSecretCredential(options.TenantId, options.ClientId, options.ClientSecret);
        }
        return new DefaultAzureCredential(new DefaultAzureCredentialOptions { ManagedIdentityClientId = options.ManagedIdentityClientId });
    }
}
