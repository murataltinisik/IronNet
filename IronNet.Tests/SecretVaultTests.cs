using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Security.KeyVault.Secrets;
using IronNet.Secrets.AzureKeyVault;
using IronNet.Secrets.Vault;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace IronNet.Tests;

public class SecretVaultTests
{
    /// <summary>A Vault server with KV v2 secrets and AppRole login.</summary>
    private sealed class FakeVault : HttpMessageHandler
    {
        public Dictionary<string, object> Secrets { get; } = new();
        public List<string> Calls { get; } = [];
        public string ValidToken { get; set; } = "root";
        public int Logins { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.AbsolutePath;
            Calls.Add($"{request.Method} {path} ns={string.Join(",", request.Headers.TryGetValues("X-Vault-Namespace", out var ns) ? ns : [])}");
            if (path == "/v1/auth/approle/login")
            {
                var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                if (body.GetProperty("role_id").GetString() != "role" || body.GetProperty("secret_id").GetString() != "secret")
                    return Json(HttpStatusCode.BadRequest, new { errors = new[] { "invalid role or secret ID" } });
                Logins++;
                ValidToken = $"t{Logins}";
                return Json(HttpStatusCode.OK, new { auth = new { client_token = ValidToken, lease_duration = 3600 } });
            }
            if (!request.Headers.TryGetValues("X-Vault-Token", out var token) || token.Single() != ValidToken)
                return Json(HttpStatusCode.Forbidden, new { errors = new[] { "permission denied" } });
            const string prefix = "/v1/secret/data/";
            if (path.StartsWith(prefix) && Secrets.TryGetValue(path[prefix.Length..], out var data))
                return Json(HttpStatusCode.OK, new { data = new { data, metadata = new { version = 1 } } });
            return Json(HttpStatusCode.NotFound, new { errors = Array.Empty<string>() });
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object body)
            => new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }

    private static IConfigurationRoot Build(FakeVault vault, Action<VaultOptions> configure)
    {
        var options = new VaultOptions { Address = "http://vault:8200", Token = "root", HttpMessageHandler = vault };
        configure(options);
        return new ConfigurationBuilder().AddIronNetVault(options).Build();
    }

    [Fact]
    public void Loads_kv2_secrets_into_configuration_keys()
    {
        var vault = new FakeVault();
        vault.Secrets["orders/production"] = new Dictionary<string, object>
        {
            ["IronNet__Services__Jwt__Secret"] = "jwt-secret",
            ["ConnectionStrings:Default"] = "Server=db",
            ["Smtp"] = new { Host = "mail", Port = 587, Tls = true },
            ["Hosts"] = new[] { "a", "b" }
        };
        vault.Secrets["shared/rabbit"] = new Dictionary<string, object> { ["Url"] = "amqp://x" };

        var config = Build(vault, o =>
        {
            o.Namespace = "team-a";
            o.Secrets = [new VaultSecret { Path = "orders/production" }, new VaultSecret { Path = "shared/rabbit", Prefix = "IronNet:Services:RabbitMq" }];
        });

        Assert.Equal("jwt-secret", config["IronNet:Services:Jwt:Secret"]);
        Assert.Equal("Server=db", config.GetConnectionString("Default"));
        Assert.Equal("587", config["Smtp:Port"]);
        Assert.Equal("true", config["Smtp:Tls"]);
        Assert.Equal("b", config["Hosts:1"]);
        Assert.Equal("amqp://x", config["IronNet:Services:RabbitMq:Url"]);
        Assert.All(vault.Calls, c => Assert.EndsWith("ns=team-a", c));
    }

    [Fact]
    public void AppRole_logs_in_and_again_when_the_token_is_revoked()
    {
        var vault = new FakeVault();
        vault.Secrets["app"] = new Dictionary<string, object> { ["Key"] = "v1" };
        var options = new VaultOptions
        {
            Address = "http://vault:8200", Auth = VaultAuthMethod.AppRole, RoleId = "role", SecretId = "secret",
            HttpMessageHandler = vault, Secrets = [new VaultSecret { Path = "app" }]
        };
        var config = new ConfigurationBuilder().AddIronNetVault(options).Build();
        Assert.Equal("v1", config["Key"]);
        Assert.Equal(1, vault.Logins);

        vault.ValidToken = "revoked";
        vault.Secrets["app"] = new Dictionary<string, object> { ["Key"] = "v2" };
        config.Reload();
        Assert.Equal("v2", config["Key"]);
        Assert.Equal(2, vault.Logins);
    }

    [Fact]
    public void Startup_errors_name_the_secret_but_not_the_token()
    {
        var vault = new FakeVault();
        var ex = Assert.Throws<InvalidOperationException>(() => Build(vault, o => o.Secrets = [new VaultSecret { Path = "missing" }]));
        Assert.Contains("secret/missing", ex.Message);

        var denied = Assert.Throws<InvalidOperationException>(() => Build(vault, o => { o.Token = "s.wrong-token"; o.Secrets = [new VaultSecret { Path = "x" }]; }));
        Assert.Contains("403", denied.Message);
        Assert.DoesNotContain("wrong-token", denied.Message);

        var optional = Build(vault, o => { o.Optional = true; o.Secrets = [new VaultSecret { Path = "missing" }]; });
        Assert.Null(optional["Anything"]);
    }

    [Fact]
    public async Task Periodic_reload_raises_the_change_token_only_when_values_change()
    {
        var vault = new FakeVault();
        vault.Secrets["app"] = new Dictionary<string, object> { ["Key"] = "v1" };
        var config = Build(vault, o => { o.ReloadIntervalSeconds = 1; o.Secrets = [new VaultSecret { Path = "app" }]; });

        var changed = new TaskCompletionSource();
        ChangeToken.OnChange(config.GetReloadToken, () => changed.TrySetResult());
        await Task.Delay(1500);
        Assert.False(changed.Task.IsCompleted);

        vault.Secrets["app"] = new Dictionary<string, object> { ["Key"] = "v2" };
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("v2", config["Key"]);
        foreach (var provider in config.Providers) (provider as IDisposable)?.Dispose();
    }

    [Fact]
    public void Key_vault_names_map_to_keys_and_the_prefix_selects_the_application()
    {
        var manager = new PrefixKeyVaultSecretManager("orders-");
        var mine = SecretModelFactory.SecretProperties(name: "orders-IronNet--Services--Jwt--Secret");
        var other = SecretModelFactory.SecretProperties(name: "billing-IronNet--Services--Jwt--Secret");
        Assert.True(manager.Load(mine));
        Assert.False(manager.Load(other));
        Assert.Equal("IronNet:Services:Jwt:Secret", manager.GetKey(SecretModelFactory.KeyVaultSecret(mine, "x")));

        var config = new ConfigurationManager();
        int sources = config.Sources.Count;
        config.AddIronNetAzureKeyVault();   // no VaultUri: nothing added, development uses user secrets
        Assert.Equal(sources, config.Sources.Count);
    }
}
