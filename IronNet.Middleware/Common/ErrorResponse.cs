namespace IronNet.Middleware.Common;

/// <summary>
/// The standard error response shape returned by ExceptionHandlingMiddleware
/// for any failed request.
/// </summary>
public class ErrorResponse
{
    public bool Success { get; init; } = false;
    public string Message { get; init; } = string.Empty;
    public IEnumerable<string>? Errors { get; init; }

    /// <summary>The exception's type name (e.g. "ValidationException"), for client-side error handling/logging.</summary>
    public string? ErrorType { get; init; }

    /// <summary>A unique identifier for this occurrence, allowing the user to reference it when reporting an issue.</summary>
    public string TraceId { get; init; } = Guid.NewGuid().ToString();

    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;

    public string Path { get; init; } = string.Empty;
}