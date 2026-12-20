using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using FluentValidation;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Mail;
using IronNet.Middleware.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Middleware;

/// <summary>
/// Turns every exception into a JSON error response.
/// <list type="bullet">
/// <item>SafeException (and derived): its StatusCode and its (localized) message.</item>
/// <item>FluentValidation ValidationException: 400 with messages, also grouped per property.</item>
/// <item>EF DbUpdateConcurrencyException: 409 (someone else changed the record).</item>
/// <item>Client went away (request aborted): nothing is written, no alert.</item>
/// <item>Anything else: 500 with a generic message; the exception is logged
/// with the correlation id and, throttled, mailed to the configured address.</item>
/// </list>
/// </summary>
public class ExceptionHandlingMiddleware
{
    // Last alert time per "type|path", shared by all requests of the process.
    private static readonly ConcurrentDictionary<string, DateTime> LastAlerts = new();

    private static readonly JsonSerializerOptions ProblemJson = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ExceptionHandlingOptions _options;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IServiceScopeFactory _scopeFactory;

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        IOptions<ExceptionHandlingOptions> options,
        ILogger<ExceptionHandlingMiddleware> logger,
        IServiceScopeFactory scopeFactory)
    {
        _next = next;
        _options = options.Value;
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    public async Task InvokeAsync(HttpContext context, ILocalizationService localizationService)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client disconnected; there is nobody to answer and nothing went wrong.
            context.Response.StatusCode = 499;
        }
        catch (Exception exception)
        {
            await HandleExceptionAsync(context, exception, localizationService);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception, ILocalizationService localizationService)
    {
        string traceId = context.Items[CorrelationIdMiddleware.HttpContextItemKey] as string ?? context.TraceIdentifier;
        var (statusCode, message, errors, fieldErrors) = MapException(exception, localizationService);
        bool unexpected = statusCode >= 500;

        if (unexpected)
            _logger.LogError(exception, "Unhandled exception on {Method} {Path} (trace {TraceId})", context.Request.Method, context.Request.Path, traceId);
        else
            _logger.LogInformation("{ErrorType} on {Path}: {Message}", exception.GetType().Name, context.Request.Path, exception.Message);

        if (context.Response.HasStarted)
        {
            // Headers are already sent: an error body can no longer be written.
            // Rethrowing lets the server abort the connection.
            _logger.LogWarning("The response had already started; the error response could not be written (trace {TraceId}).", traceId);
            throw exception;
        }

        var response = new ErrorResponse
        {
            Status = statusCode,
            Message = message,
            Errors = errors,
            ValidationErrors = fieldErrors,
            ErrorType = exception.GetType().Name,
            TraceId = traceId,
            Path = context.Request.Path
        };

        if (unexpected && _options.NotifyOnUnhandledException && ShouldAlert(exception, response.Path))
            QueueAlert(exception, response);

        context.Response.Clear();
        context.Response.StatusCode = statusCode;

        if (_options.UseProblemDetails)
        {
            var problem = new ProblemDetails
            {
                Type = $"https://httpstatuses.io/{statusCode}",
                Title = ReasonPhrase(statusCode),
                Status = statusCode,
                Detail = message,
                Instance = response.Path
            };
            problem.Extensions["traceId"] = traceId;
            problem.Extensions["errorType"] = response.ErrorType;
            if (fieldErrors is not null) problem.Extensions["errors"] = fieldErrors;

            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(problem, ProblemJson));
            return;
        }

        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(response));
    }

    private bool ShouldAlert(Exception exception, string path)
    {
        if (string.IsNullOrWhiteSpace(_options.AlertRecipientEmail)) return false;

        string key = $"{exception.GetType().FullName}|{path}";
        DateTime now = DateTime.UtcNow;
        var window = TimeSpan.FromMinutes(Math.Max(0, _options.AlertThrottleMinutes));

        while (true)
        {
            if (!LastAlerts.TryGetValue(key, out var last))
            {
                if (LastAlerts.TryAdd(key, now)) return true;
                continue;
            }

            if (now - last < window) return false;
            if (LastAlerts.TryUpdate(key, now, last)) return true;
        }
    }

    /// <summary>
    /// Sends the alert in the background with its own DI scope: the response
    /// is not delayed by SMTP, and the request's scoped services may already
    /// be disposed when the mail goes out.
    /// </summary>
    private void QueueAlert(Exception exception, ErrorResponse response)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var mailService = scope.ServiceProvider.GetService<IMailService>();
                if (mailService is null) return;

                string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

                await mailService.SendAsync(new SmtpMailMessage
                {
                    To = { _options.AlertRecipientEmail },
                    Subject = $"[{_options.ApplicationName}] Unhandled Exception - {exception.GetType().Name}",
                    IsHtml = true,
                    Body = $"""
                        <h2>Unhandled Exception</h2>
                        <p><strong>Trace ID:</strong> {Encode(response.TraceId)}</p>
                        <p><strong>Time (UTC):</strong> {response.OccurredAt:O}</p>
                        <p><strong>Path:</strong> {Encode(response.Path)}</p>
                        <p><strong>Type:</strong> {Encode(exception.GetType().FullName)}</p>
                        <p><strong>Message:</strong> {Encode(exception.Message)}</p>
                        <pre>{Encode(exception.ToString())}</pre>
                        """
                });
            }
            catch (Exception mailException)
            {
                _logger.LogWarning(mailException, "The exception alert mail could not be sent (trace {TraceId}).", response.TraceId);
            }
        });
    }

    private static (int StatusCode, string Message, IEnumerable<string>? Errors, IDictionary<string, string[]>? FieldErrors) MapException(
        Exception exception, ILocalizationService localizationService)
    {
        switch (exception)
        {
            case ValidationException validation:
                var fieldErrors = validation.Errors
                    .GroupBy(e => e.PropertyName ?? string.Empty)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

                return (StatusCodes.Status400BadRequest,
                    localizationService.Translate("Exceptions.ValidationFailed"),
                    validation.Errors.Select(e => e.ErrorMessage),
                    fieldErrors);

            // Thrown by IronNet.Core, which has no localization: the message comes from the language
            // files and the parser's own text (with the position of the error) stays in Errors.
            case InvalidFilterException filter:
                string text = localizationService.Translate("Exceptions.Filter.Invalid");
                return (StatusCodes.Status400BadRequest,
                    string.IsNullOrEmpty(text) || text == "Exceptions.Filter.Invalid" ? "The filter or sort is not valid." : text,
                    [filter.Message], null);

            case SafeException safe:
                return (safe.StatusCode, safe.Message, null, null);

            // Matched by name: IronNet.Middleware does not reference EF Core.
            case not null when exception.GetType().Name == "DbUpdateConcurrencyException":
                return (StatusCodes.Status409Conflict, localizationService.Translate("Exceptions.ConcurrencyConflict"), null, null);

            default:
                return (StatusCodes.Status500InternalServerError, localizationService.Translate("Exceptions.Unexpected"), null, null);
        }
    }

    private static string ReasonPhrase(int statusCode)
        => Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(statusCode) is { Length: > 0 } phrase ? phrase : "Error";
}
