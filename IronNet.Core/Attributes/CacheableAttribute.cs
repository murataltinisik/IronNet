namespace IronNet.Core.Attributes;

/// <summary>
/// Caches the response of a query (CachingBehavior). The key may contain
/// "{PropertyName}" placeholders that are replaced with the request's values,
/// e.g. [Cacheable("Products:{Page}:{Size}")].
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class CacheableAttribute : Attribute
{
    public string CacheKey { get; set; }
    public int ExpirationInMinutes { get; set; }

    /// <summary>
    /// Appends the current user's id to the cache key. Set it on every query
    /// whose result depends on who is asking ("my orders", "my profile"):
    /// without it the first caller's data would be served to everyone.
    /// Anonymous callers share one "anonymous" entry. Remember that
    /// [CacheRemove] prefixes must then cover the per-user keys too
    /// (e.g. remove by prefix "Orders:").
    /// </summary>
    public bool PerUser { get; set; }

    public CacheableAttribute(string cacheKey, int expirationInMinutes = 60)
    {
        CacheKey = cacheKey;
        ExpirationInMinutes = expirationInMinutes;
    }
}
