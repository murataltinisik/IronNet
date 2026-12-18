namespace IronNet.Core.Features;

/// <summary>
/// One feature flag. A user sees the feature when <see cref="Enabled"/> is
/// true and they match the targeting: listed users always, otherwise the
/// role/tenant lists (when given) and the rollout percentage.
/// </summary>
public sealed class FeatureFlag
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Master switch: false turns the feature off for everybody.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Share of users (0–100) that get the feature. Sticky: the same user
    /// always falls on the same side (hash of feature + user id).
    /// Anonymous callers count as outside the rollout unless it is 100.
    /// </summary>
    public int Percentage { get; set; } = 100;

    /// <summary>User ids that always get the feature (testers, beta users).</summary>
    public List<string> Users { get; set; } = [];

    /// <summary>When not empty, only users with one of these roles.</summary>
    public List<string> Roles { get; set; } = [];

    /// <summary>When not empty, only these tenants.</summary>
    public List<string> Tenants { get; set; } = [];

    /// <summary>Optional window in UTC: before/after it the feature is off.</summary>
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
}

/// <summary>Checks feature flags for the current user and tenant.</summary>
public interface IFeatureFlags
{
    /// <summary>True when <paramref name="feature"/> is on for the caller; unknown features are off.</summary>
    Task<bool> IsEnabledAsync(string feature, CancellationToken cancellationToken = default);
}

/// <summary>Changes flags at run time (admin panel); changes reach every instance through the cache.</summary>
public interface IFeatureFlagManager
{
    Task<IReadOnlyList<FeatureFlag>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<FeatureFlag?> GetAsync(string feature, CancellationToken cancellationToken = default);

    /// <summary>Creates or replaces a flag; it overrides the one in configuration.</summary>
    Task SetAsync(FeatureFlag flag, CancellationToken cancellationToken = default);

    /// <summary>Removes the run-time override; the configured flag (if any) applies again.</summary>
    Task ResetAsync(string feature, CancellationToken cancellationToken = default);
}
