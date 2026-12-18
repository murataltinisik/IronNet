namespace IronNet.Core.Attributes;

/// <summary>
/// Makes a command idempotent (IdempotencyBehavior): the first response for
/// an IdempotencyKey is stored and returned again for every repeat of the
/// same key, and a repeat that arrives while the first one is still running
/// is rejected with 409 instead of executing twice. The request must
/// implement IIdempotentRequest.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class IdempotentAttribute : Attribute
{
    public int ExpirationInMinutes { get; }

    /// <summary>
    /// Scopes the key to the current user (default). Without it, two users
    /// who happen to send the same key would receive each other's response.
    /// Turn it off only for anonymous endpoints where the key is a
    /// server-issued, unguessable value.
    /// </summary>
    public bool PerUser { get; set; } = true;

    public IdempotentAttribute(int expirationInMinutes = 1440) // default: 24 hours
    {
        ExpirationInMinutes = expirationInMinutes;
    }
}
