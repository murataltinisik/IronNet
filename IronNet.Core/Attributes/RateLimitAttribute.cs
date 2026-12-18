namespace IronNet.Core.Attributes;

/// <summary>
/// Overrides the global rate limit (RateLimitOptions) for one request type.
/// Use it to tighten expensive or abuse-prone endpoints (password reset,
/// export) or to loosen cheap, frequently polled ones.
/// <example>[RateLimit(maxRequests: 3, windowSeconds: 300)] // 3 per 5 minutes</example>
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class RateLimitAttribute : Attribute
{
    /// <summary>Requests allowed per caller IP inside one window.</summary>
    public int MaxRequests { get; }

    /// <summary>Length of the counting window, in seconds. Also the first ban length.</summary>
    public int WindowSeconds { get; }

    public RateLimitAttribute(int maxRequests, int windowSeconds = 60)
    {
        if (maxRequests < 1) throw new ArgumentOutOfRangeException(nameof(maxRequests));
        if (windowSeconds < 1) throw new ArgumentOutOfRangeException(nameof(windowSeconds));

        MaxRequests = maxRequests;
        WindowSeconds = windowSeconds;
    }
}
