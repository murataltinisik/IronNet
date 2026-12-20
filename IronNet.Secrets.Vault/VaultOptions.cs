namespace IronNet.Secrets.Vault;

public enum VaultAuthMethod
{
    /// <summary><see cref="VaultOptions.Token"/>, or the VAULT_TOKEN environment variable.</summary>
    Token,
    /// <summary><see cref="VaultOptions.RoleId"/> and <see cref="VaultOptions.SecretId"/> (servers, CI).</summary>
    AppRole,
    /// <summary>The pod's service account token, for Vault's Kubernetes auth method.</summary>
    Kubernetes
}

/// <summary>A KV v2 secret to load.</summary>
public sealed class VaultSecret
{
    /// <summary>Path below the mount, e.g. "myapp/production".</summary>
    public string Path { get; set; } = "";

    /// <summary>
    /// Put in front of every key of the secret, e.g. "IronNet:Services:Jwt" for a secret holding only "Secret".
    /// Empty when the secret's keys are already full configuration keys ("IronNet:Services:Jwt:Secret" or
    /// "IronNet__Services__Jwt__Secret").
    /// </summary>
    public string? Prefix { get; set; }
}

/// <summary>
/// Settings of the Vault source (section "IronNet:Vault", read from the configuration added before it:
/// appsettings and environment variables). <see cref="Address"/> and <see cref="Token"/> fall back to
/// VAULT_ADDR and VAULT_TOKEN.
/// </summary>
public sealed class VaultOptions
{
    public string? Address { get; set; }

    /// <summary>Vault Enterprise / HCP namespace (X-Vault-Namespace).</summary>
    public string? Namespace { get; set; }

    public VaultAuthMethod Auth { get; set; } = VaultAuthMethod.Token;

    public string? Token { get; set; }

    public string? RoleId { get; set; }

    /// <summary>AppRole secret id; prefer the VAULT_SECRET_ID environment variable to a file in the repository.</summary>
    public string? SecretId { get; set; }

    /// <summary>Kubernetes auth role.</summary>
    public string? Role { get; set; }

    /// <summary>Mount path of the auth method ("approle", "kubernetes" by default).</summary>
    public string? AuthMount { get; set; }

    public string ServiceAccountTokenPath { get; set; } = "/var/run/secrets/kubernetes.io/serviceaccount/token";

    /// <summary>Mount of the KV v2 engine.</summary>
    public string Mount { get; set; } = "secret";

    public List<VaultSecret> Secrets { get; set; } = [];

    /// <summary>Reads the secrets again this often (0: only at startup). Changed values raise the reload token, so IOptionsMonitor sees them.</summary>
    public int ReloadIntervalSeconds { get; set; }

    /// <summary>When true, an unreachable Vault at startup leaves the values out instead of stopping the application.</summary>
    public bool Optional { get; set; }

    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Failures of a periodic reload (the previous values are kept). Startup failures throw.</summary>
    public Action<Exception>? OnReloadError { get; set; }

    /// <summary>For tests and proxies.</summary>
    public HttpMessageHandler? HttpMessageHandler { get; set; }
}
