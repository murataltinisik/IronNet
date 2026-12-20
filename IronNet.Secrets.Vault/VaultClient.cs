using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IronNet.Secrets.Vault;

/// <summary>The few Vault calls the configuration source needs.</summary>
internal sealed class VaultClient : IDisposable
{
    private readonly VaultOptions _options;
    private readonly HttpClient _http;
    private string? _token;
    private DateTimeOffset _tokenExpires = DateTimeOffset.MaxValue;

    public VaultClient(VaultOptions options)
    {
        _options = options;
        string address = options.Address ?? Environment.GetEnvironmentVariable("VAULT_ADDR")
            ?? throw new InvalidOperationException("Vault: set IronNet:Vault:Address or VAULT_ADDR.");
        _http = options.HttpMessageHandler is { } handler ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.BaseAddress = new Uri(address.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        var ns = options.Namespace ?? Environment.GetEnvironmentVariable("VAULT_NAMESPACE");
        if (!string.IsNullOrEmpty(ns)) _http.DefaultRequestHeaders.Add("X-Vault-Namespace", ns);
    }

    public async Task<IReadOnlyDictionary<string, string?>> ReadAsync(VaultSecret secret, CancellationToken ct)
    {
        string path = $"v1/{_options.Mount.Trim('/')}/data/{secret.Path.Trim('/')}";
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, path), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException($"Vault: no secret at {_options.Mount}/{secret.Path} (is the engine KV v2?).");
        await EnsureAsync(response, $"reading {_options.Mount}/{secret.Path}", ct);

        var body = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        var data = body?["data"]?["data"] as JsonObject ?? [];
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string prefix = string.IsNullOrEmpty(secret.Prefix) ? "" : Normalize(secret.Prefix).TrimEnd(':') + ":";
        foreach (var (key, value) in data) Flatten(values, prefix + Normalize(key), value);
        return values;
    }

    private static string Normalize(string key) => key.Replace("__", ":");

    /// <summary>Nested JSON (objects, arrays) becomes configuration keys the way appsettings.json does.</summary>
    private static void Flatten(Dictionary<string, string?> values, string key, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (k, v) in obj) Flatten(values, $"{key}:{Normalize(k)}", v);
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++) Flatten(values, $"{key}:{i}", array[i]);
                break;
            case JsonValue value:
                values[key] = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                break;
            default:
                values[key] = null;
                break;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> create, CancellationToken ct)
    {
        await EnsureTokenAsync(ct);
        var request = create();
        request.Headers.Add("X-Vault-Token", _token);
        var response = await _http.SendAsync(request, ct);
        // An expired or revoked token from a login method: log in again once.
        if (response.StatusCode == HttpStatusCode.Forbidden && _options.Auth != VaultAuthMethod.Token)
        {
            response.Dispose();
            _token = null;
            await EnsureTokenAsync(ct);
            request = create();
            request.Headers.Add("X-Vault-Token", _token);
            response = await _http.SendAsync(request, ct);
        }
        return response;
    }

    private async Task EnsureTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _tokenExpires) return;
        switch (_options.Auth)
        {
            case VaultAuthMethod.Token:
                _token = _options.Token ?? Environment.GetEnvironmentVariable("VAULT_TOKEN")
                    ?? throw new InvalidOperationException("Vault: set IronNet:Vault:Token or VAULT_TOKEN.");
                return;
            case VaultAuthMethod.AppRole:
                string roleId = _options.RoleId ?? Environment.GetEnvironmentVariable("VAULT_ROLE_ID")
                    ?? throw new InvalidOperationException("Vault: set IronNet:Vault:RoleId or VAULT_ROLE_ID.");
                string secretId = _options.SecretId ?? Environment.GetEnvironmentVariable("VAULT_SECRET_ID")
                    ?? throw new InvalidOperationException("Vault: set IronNet:Vault:SecretId or VAULT_SECRET_ID.");
                await LoginAsync(_options.AuthMount ?? "approle", new { role_id = roleId, secret_id = secretId }, ct);
                return;
            case VaultAuthMethod.Kubernetes:
                string role = _options.Role ?? throw new InvalidOperationException("Vault: set IronNet:Vault:Role for Kubernetes auth.");
                string jwt = (await File.ReadAllTextAsync(_options.ServiceAccountTokenPath, ct)).Trim();
                await LoginAsync(_options.AuthMount ?? "kubernetes", new { role, jwt }, ct);
                return;
        }
    }

    private async Task LoginAsync(string mount, object body, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync($"v1/auth/{mount.Trim('/')}/login", body, ct);
        await EnsureAsync(response, $"logging in with {mount}", ct);
        var json = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        _token = json?["auth"]?["client_token"]?.GetValue<string>() ?? throw new InvalidOperationException("Vault: the login returned no token.");
        long lease = json["auth"]?["lease_duration"]?.GetValue<long>() ?? 0;
        // Log in again a little before the token runs out rather than renewing: logins are cheap and
        // a renewable token still reaches its max TTL.
        _tokenExpires = lease > 0 ? DateTimeOffset.UtcNow.AddSeconds(lease * 0.8) : DateTimeOffset.MaxValue;
    }

    private static async Task EnsureAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string errors = "";
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
            if (json?["errors"] is JsonArray list) errors = ": " + string.Join("; ", list.Select(e => e?.ToString()));
        }
        catch (JsonException)
        {
        }
        throw new InvalidOperationException($"Vault: {what} failed with {(int)response.StatusCode}{errors}");
    }

    public void Dispose() => _http.Dispose();
}
