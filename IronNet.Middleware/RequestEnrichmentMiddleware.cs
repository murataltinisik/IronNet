using System.Diagnostics;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace IronNet.Middleware;

/// <summary>
/// Attaches request-scoped context (user, IP, path, correlation ID) to
/// every log entry emitted during this request via Serilog's LogContext,
/// and emits a single summary log entry once the request completes,
/// recording its final status code and execution time.
/// </summary>
public class RequestEnrichmentMiddleware
{
    private readonly RequestDelegate _next;

    public RequestEnrichmentMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ICurrentUserService currentUserService, IIpService ipService, ILogger<RequestEnrichmentMiddleware> logger)
    {
        string correlationIdRaw = context.Items[CorrelationIdMiddleware.HttpContextItemKey] as string ?? Guid.NewGuid().ToString();
        Guid correlationId = Guid.TryParse(correlationIdRaw, out var parsedCorrelationId) ? parsedCorrelationId : Guid.NewGuid();

        Guid? userId = Guid.TryParse(currentUserService.UserId, out var parsedUserId) ? parsedUserId : null;
        string? ipAddress = ipService.GetIpAddress();
        string? userAgent = ipService.GetUserAgent();

        var stopwatch = Stopwatch.StartNew();

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("UserId", userId))
        using (LogContext.PushProperty("IpAddress", ipAddress))
        using (LogContext.PushProperty("UserAgent", userAgent))
        using (LogContext.PushProperty("RequestPath", context.Request.Path.ToString()))
        using (LogContext.PushProperty("RequestMethod", context.Request.Method))
        {
            try
            {
                await _next(context);
            }
            finally
            {
                stopwatch.Stop();
                int executionTimeMs = (int)stopwatch.ElapsedMilliseconds;

                using (LogContext.PushProperty("ResponseStatusCode", context.Response.StatusCode))
                using (LogContext.PushProperty("ExecutionTimeMs", executionTimeMs))
                {
                    logger.LogInformation(
                        "Request completed: {RequestMethod} {RequestPath} responded {ResponseStatusCode} in {ExecutionTimeMs}ms",
                        context.Request.Method,
                        context.Request.Path,
                        context.Response.StatusCode,
                        executionTimeMs);
                }
            }
        }
    }
}