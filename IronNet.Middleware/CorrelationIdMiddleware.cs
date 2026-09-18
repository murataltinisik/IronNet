using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Assigns a unique correlation ID to every request, either reusing one
/// supplied by the client (e.g. from an upstream service) via the
/// X-Correlation-Id header, or generating a new one. The ID is echoed
/// back in the response header and stored on HttpContext.Items so
/// downstream code (e.g. RequestEnrichmentMiddleware) can attach it to
/// log entries, allowing all logs from a single request to be traced
/// together.
/// </summary>
public class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    public const string HttpContextItemKey = "CorrelationId";

    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        string correlationId = context.Request.Headers.TryGetValue(HeaderName, out var existing) && !string.IsNullOrWhiteSpace(existing)
            ? existing.ToString()
            : Guid.NewGuid().ToString();

        context.Items[HttpContextItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        await _next(context);
    }
}