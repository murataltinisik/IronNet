using System.Text.Json;
using FluentValidation;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Mail;
using IronNet.Middleware.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Middleware;

/// <summary>
/// Catches all unhandled exceptions and converts them into a consistent
/// JSON error response, mapping known exception types to appropriate
/// HTTP status codes. Unexpected (non-SafeException) errors are also
/// emailed to a configured recipient, since they likely indicate a bug
/// or infrastructure failure requiring developer attention. Should be
/// registered first in the pipeline, so it wraps every subsequent
/// middleware, authentication, and controller execution.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ExceptionHandlingOptions _options;

    // Only Singleton-safe dependencies belong in the constructor —
    // ASP.NET Core resolves middleware constructors from the root
    // container, which cannot supply Scoped services like
    // ILocalizationService or IMailService.
    public ExceptionHandlingMiddleware(RequestDelegate next, IOptions<ExceptionHandlingOptions> options)
    {
        _next = next;
        _options = options.Value;
    }

    // Scoped dependencies are resolved per-request via InvokeAsync's
    // parameters instead, which ASP.NET Core supports natively.
    public async Task InvokeAsync(HttpContext context, ILocalizationService localizationService, IMailService mailService)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception)
        {
            await HandleExceptionAsync(context, exception, localizationService, mailService);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception, ILocalizationService localizationService, IMailService mailService)
    {
        var (statusCode, message, errors) = MapException(exception, localizationService);

        var response = new ErrorResponse
        {
            Message = message,
            Errors = errors,
            ErrorType = exception.GetType().Name,
            Path = context.Request.Path
        };

        if (exception is not SafeException && exception is not ValidationException && _options.NotifyOnUnhandledException)
        {
            await SendAlertEmailAsync(exception, response, mailService);
        }

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsync(JsonSerializer.Serialize(response));
    }

    private async Task SendAlertEmailAsync(Exception exception, ErrorResponse response, IMailService mailService)
    {
        try
        {
            var mailMessage = new SmtpMailMessage
            {
                To = { _options.AlertRecipientEmail },
                Subject = $"[{_options.ApplicationName}] Unhandled Exception - {exception.GetType().Name}",
                IsHtml = true,
                Body = $"""
                    <h2>Unhandled Exception</h2>
                    <p><strong>Trace ID:</strong> {response.TraceId}</p>
                    <p><strong>Time (UTC):</strong> {response.OccurredAt:O}</p>
                    <p><strong>Path:</strong> {response.Path}</p>
                    <p><strong>Type:</strong> {exception.GetType().FullName}</p>
                    <p><strong>Message:</strong> {exception.Message}</p>
                    <pre>{exception.StackTrace}</pre>
                    """
            };

            await mailService.SendAsync(mailMessage);
        }
        catch
        {
            // Alerting failure must never cascade into a second unhandled exception.
        }
    }

    private static (int StatusCode, string Message, IEnumerable<string>? Errors) MapException(Exception exception, ILocalizationService localizationService)
    {
        return exception switch
        {
            UnauthenticatedException ex => (StatusCodes.Status401Unauthorized, ex.Message, null),
            ForbiddenException ex => (StatusCodes.Status403Forbidden, ex.Message, null),
            RateLimitExceededException ex => (StatusCodes.Status429TooManyRequests, ex.Message, null),

            ValidationException ex => (
                StatusCodes.Status400BadRequest,
                localizationService.Translate("Exceptions.ValidationFailed"),
                ex.Errors.Select(e => e.ErrorMessage)),

            SafeException ex => (StatusCodes.Status400BadRequest, ex.Message, null),

            _ => (StatusCodes.Status500InternalServerError, localizationService.Translate("Exceptions.Unexpected"), null)
        };
    }
}