using Microsoft.Extensions.Configuration;

namespace IronNet.Secrets.Vault;

public sealed class VaultConfigurationSource(VaultOptions options) : IConfigurationSource
{
    public VaultOptions Options { get; } = options;

    public IConfigurationProvider Build(IConfigurationBuilder builder) => new VaultConfigurationProvider(Options);
}

/// <summary>
/// Configuration values from Vault KV v2 secrets. Later secrets in <see cref="VaultOptions.Secrets"/> win over
/// earlier ones; sources added after this one (e.g. command-line arguments) win over Vault.
/// </summary>
public sealed class VaultConfigurationProvider : ConfigurationProvider, IDisposable
{
    private readonly VaultOptions _options;
    private readonly VaultClient _client;
    private readonly CancellationTokenSource _stop = new();
    private Task? _reloading;

    public VaultConfigurationProvider(VaultOptions options)
    {
        _options = options;
        _client = new VaultClient(options);
    }

    public override void Load()
    {
        try
        {
            // Configuration providers load synchronously; the host is not running yet, so blocking here is fine.
            Data = Task.Run(() => ReadAllWithRetryAsync(_stop.Token)).GetAwaiter().GetResult();
        }
        catch (Exception) when (_options.Optional)
        {
            Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }
        if (_options.ReloadIntervalSeconds > 0 && _reloading is null) _reloading = ReloadLoopAsync();
    }

    private async Task<IDictionary<string, string?>> ReadAllAsync(CancellationToken ct)
    {
        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var secret in _options.Secrets)
            foreach (var (key, value) in await _client.ReadAsync(secret, ct))
                data[key] = value;
        return data;
    }

    private async Task<IDictionary<string, string?>> ReadAllWithRetryAsync(CancellationToken ct)
    {
        // Vault and the application often start together (compose, Kubernetes); give it a moment.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await ReadAllAsync(ct);
            }
            catch (HttpRequestException) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            }
        }
    }

    private async Task ReloadLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.ReloadIntervalSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                try
                {
                    var next = await ReadAllAsync(_stop.Token);
                    if (Same(next, Data)) continue;
                    Data = next;
                    OnReload();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _options.OnReloadError?.Invoke(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static bool Same(IDictionary<string, string?> a, IDictionary<string, string?> b)
        => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    public void Dispose()
    {
        _stop.Cancel();
        _client.Dispose();
        _stop.Dispose();
    }
}
