namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a command as idempotent, instructing IdempotencyBehavior to
/// cache its result keyed by the request's IdempotencyKey property,
/// so retried requests with the same key return the original result
/// instead of re-executing the handler.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class IdempotentAttribute : Attribute
{
    public int ExpirationInMinutes { get; }

    public IdempotentAttribute(int expirationInMinutes = 1440) // default: 24 hours
    {
        ExpirationInMinutes = expirationInMinutes;
    }
}