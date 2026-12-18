namespace IronNet.Core.Audit;

/// <summary>
/// Where the framework's AuditBehavior stores audit entries. The framework
/// cannot know the application's audit table, so the application implements
/// this single method (usually by adding an AuditLog entity through its
/// repository) and registers it; AuditBehavior does the rest (attribute
/// lookup, masking of [SensitiveData] properties, user/IP capture).
/// </summary>
public interface IAuditLogWriter
{
    /// <summary>
    /// Persists one audit entry. Called after the request's handler
    /// succeeded. Should not throw for storage problems it can tolerate,
    /// because the user's action has already been carried out.
    /// </summary>
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>One audited action, produced by AuditBehavior and handed to <see cref="IAuditLogWriter"/>.</summary>
public sealed class AuditEntry
{
    /// <summary>The value from [AuditLog(action)], e.g. ActionLogType.Create.</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>Request type name, e.g. "CreateProductCommand".</summary>
    public string RequestName { get; init; } = string.Empty;

    /// <summary>Id of the authenticated user; null for anonymous and API key calls.</summary>
    public string? UserId { get; init; }

    /// <summary>Verified API key id when the request was authenticated with a key.</summary>
    public string? ApiKeyId { get; init; }

    public string? IpAddress { get; init; }

    public string? UserAgent { get; init; }

    /// <summary>The request serialized as JSON, with [SensitiveData] properties masked.</summary>
    public string? RequestJson { get; init; }

    /// <summary>IAuditableRequest.PreviousState serialized as JSON (masked); null when not provided.</summary>
    public string? PreviousStateJson { get; init; }

    /// <summary>IAuditableRequest.CurrentState serialized as JSON (masked); null when not provided.</summary>
    public string? CurrentStateJson { get; init; }

    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
}
