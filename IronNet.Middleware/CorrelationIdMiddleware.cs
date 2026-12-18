using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Gives every request a correlation id (X-Correlation-Id), reusing the
/// caller's when it is a sane value, and echoes it in the response. The id
/// ends up in logs and error responses; a client-supplied value is accepted
/// only if it is short and made of safe characters, so it cannot inject fake
/// lines or markup into logs and alert mails.
/// </summary>
public partial class CorrelationIdMiddleware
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
        string? incoming = context.Request.Headers[HeaderName].FirstOrDefault();

        string correlationId = incoming is not null && SafeId().IsMatch(incoming)
            ? incoming
            : Guid.NewGuid().ToString();

        context.Items[HttpContextItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        await _next(context);
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex SafeId();
}
