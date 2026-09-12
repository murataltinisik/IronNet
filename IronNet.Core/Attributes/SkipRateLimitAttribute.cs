namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as exempt from RateLimitBehavior. Useful for
/// lightweight, frequently-called queries (e.g. autocomplete searches,
/// paginated listings) where rate limiting would degrade legitimate
/// usage without providing meaningful protection.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class SkipRateLimitAttribute : Attribute
{
}