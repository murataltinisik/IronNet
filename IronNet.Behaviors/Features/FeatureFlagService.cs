using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Diagnostics;
using IronNet.Core.Features;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors.Features;

/// <summary>Bound from "IronNet:FeatureFlags".</summary>
public class FeatureFlagOptions
{
    /// <summary>Flags by name: <c>"Flags": { "NewCheckout": { "Enabled": true, "Percentage": 20 } }</c>.</summary>
    public Dictionary<string, FeatureFlag> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Feature flags from configuration, overridable at run time through
/// ICacheService (with the Redis cache the change reaches every instance at
/// once). Results are remembered for the rest of the request, so a request
/// never sees a flag flip half-way.
/// </summary>
public sealed class FeatureFlagService(
    IOptionsMonitor<FeatureFlagOptions> options,
    ICacheService cache,
    ICurrentUserService? user = null,
    ITenantContext? tenant = null,
    TimeProvider? time = null) : IFeatureFlags, IFeatureFlagManager
{
    private const string KeyPrefix = "FeatureFlags:";
    private const string NamesKey = KeyPrefix + "__names";

    private readonly Dictionary<string, bool> _results = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> IsEnabledAsync(string feature, CancellationToken cancellationToken = default)
    {
        if (_results.TryGetValue(feature, out bool known)) return known;

        bool enabled = Evaluate(await GetAsync(feature, cancellationToken), user, tenant?.TenantId, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        _results[feature] = enabled;

        IronNetTelemetry.FeatureEvaluations.Add(1,
            new KeyValuePair<string, object?>("feature", feature),
            new KeyValuePair<string, object?>("result", enabled ? "on" : "off"));
        return enabled;
    }

    /// <summary>The targeting rules; see <see cref="FeatureFlag"/>.</summary>
    public static bool Evaluate(FeatureFlag? flag, ICurrentUserService? user, string? tenantId, DateTime nowUtc)
    {
        if (flag is not { Enabled: true }) return false;
        if (flag.StartsAt is { } start && nowUtc < start) return false;
        if (flag.EndsAt is { } end && nowUtc >= end) return false;

        string? userId = user is { IsAuthenticated: true } ? user.UserId : null;
        if (userId is not null && flag.Users.Contains(userId, StringComparer.Ordinal)) return true;

        if (flag.Tenants.Count > 0 && (tenantId is null || !flag.Tenants.Contains(tenantId, StringComparer.OrdinalIgnoreCase))) return false;
        if (flag.Roles.Count > 0 && (user is null || !flag.Roles.Any(user.IsInRole))) return false;

        if (flag.Percentage >= 100) return true;
        if (flag.Percentage <= 0 || userId is null) return false;
        return Bucket(flag.Name, userId) < flag.Percentage;
    }

    /// <summary>0–99, stable per feature and user; different features split users differently.</summary>
    public static int Bucket(string feature, string userId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{feature.ToLowerInvariant()}:{userId}"), hash);
        return (int)(BitConverter.ToUInt32(hash) % 100);
    }

    public async Task<FeatureFlag?> GetAsync(string feature, CancellationToken cancellationToken = default)
    {
        var flag = await cache.GetAsync<FeatureFlag>(KeyPrefix + feature.ToLowerInvariant(), cancellationToken);
        if (flag is not null) return flag;

        if (!options.CurrentValue.Flags.TryGetValue(feature, out var configured)) return null;
        if (string.IsNullOrEmpty(configured.Name)) configured.Name = feature;
        return configured;
    }

    public async Task<IReadOnlyList<FeatureFlag>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var names = new HashSet<string>(options.CurrentValue.Flags.Keys, StringComparer.OrdinalIgnoreCase);
        names.UnionWith(await cache.GetAsync<List<string>>(NamesKey, cancellationToken) ?? []);

        var flags = new List<FeatureFlag>();
        foreach (string name in names.Order(StringComparer.OrdinalIgnoreCase))
            if (await GetAsync(name, cancellationToken) is { } flag) flags.Add(flag);
        return flags;
    }

    public async Task SetAsync(FeatureFlag flag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flag.Name);
        await cache.SetAsync(KeyPrefix + flag.Name.ToLowerInvariant(), flag, expiration: null, cancellationToken);

        var names = await cache.GetAsync<List<string>>(NamesKey, cancellationToken) ?? [];
        if (!names.Contains(flag.Name, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(flag.Name);
            await cache.SetAsync(NamesKey, names, expiration: null, cancellationToken);
        }
        _results.Remove(flag.Name);
    }

    public async Task ResetAsync(string feature, CancellationToken cancellationToken = default)
    {
        await cache.RemoveAsync(KeyPrefix + feature.ToLowerInvariant(), cancellationToken);
        var names = await cache.GetAsync<List<string>>(NamesKey, cancellationToken) ?? [];
        if (names.RemoveAll(n => n.Equals(feature, StringComparison.OrdinalIgnoreCase)) > 0)
            await cache.SetAsync(NamesKey, names, expiration: null, cancellationToken);
        _results.Remove(feature);
    }
}
