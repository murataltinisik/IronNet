namespace IronNet.Middleware.Common;

/// <summary>
/// The standard error response shape returned by ExceptionHandlingMiddleware
/// for any failed request. Property names are serialized as written
/// (PascalCase); clients such as the IronNet Client read them that way.
/// </summary>
public class ErrorResponse
{
    public bool Success { get; init; } = false;

    /// <summary>The HTTP status code, repeated in the body for clients that only see the payload.</summary>
    public int Status { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>Flat list of messages (validation messages for a 400).</summary>
    public IEnumerable<string>? Errors { get; init; }

    /// <summary>
    /// Validation messages grouped by request property ("Email" → ["..."]),
    /// so a form can show each message under its own field.
    /// </summary>
    public IDictionary<string, string[]>? ValidationErrors { get; init; }

    /// <summary>The exception's type name (e.g. "ValidationException"), for client-side error handling/logging.</summary>
    public string? ErrorType { get; init; }

    /// <summary>
    /// The request's correlation id (X-Correlation-Id), the same value that
    /// is written to every log line of the request, so a user can quote it
    /// and the logs can be searched for it.
    /// </summary>
    public string TraceId { get; init; } = Guid.NewGuid().ToString();

    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;

    public string Path { get; init; } = string.Empty;
}
