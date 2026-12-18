namespace IronNet.Core.Interfaces;

/// <summary>
/// Per-request record of whether the caller proved itself with an API key.
/// Written by the application's API key verification behavior, read by
/// AuthorizationBehavior for requests marked [AllowApiKey]. Registered as
/// scoped by AddIronNetWeb().
/// </summary>
public interface IApiKeyContext
{
    /// <summary>True once a valid API key was verified for the current request.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Identifier of the verified key (e.g. its prefix or id), for auditing. Null until authenticated.</summary>
    string? KeyId { get; }

    /// <summary>
    /// Call after the supplied key has been verified. Never call it for a
    /// key that was only present but not checked.
    /// </summary>
    /// <param name="keyId">A non-secret identifier of the key (prefix or database id).</param>
    void MarkAuthenticated(string keyId);
}

/// <summary>Default in-memory <see cref="IApiKeyContext"/>; one instance per request (scoped).</summary>
public sealed class ApiKeyContext : IApiKeyContext
{
    public bool IsAuthenticated { get; private set; }

    public string? KeyId { get; private set; }

    public void MarkAuthenticated(string keyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        KeyId = keyId;
        IsAuthenticated = true;
    }
}
