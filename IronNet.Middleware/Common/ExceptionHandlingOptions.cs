namespace IronNet.Middleware.Common;

/// <summary>Bound from "IronNet:Services:ExceptionHandling".</summary>
public class ExceptionHandlingOptions
{
    /// <summary>Mail AlertRecipientEmail when an unexpected (non-SafeException) error occurs. Requires IMailService.</summary>
    public bool NotifyOnUnhandledException { get; set; } = true;

    public string AlertRecipientEmail { get; set; } = string.Empty;

    public string ApplicationName { get; set; } = "Application";

    /// <summary>
    /// At most one alert mail per exception type and path in this many
    /// minutes. An outage that throws on every request would otherwise send
    /// thousands of mails (and get the sender blocked). Every occurrence is
    /// still logged.
    /// </summary>
    public int AlertThrottleMinutes { get; set; } = 10;

    /// <summary>
    /// Answer with RFC 7807 "application/problem+json" (type, title, status,
    /// detail, instance, traceId, errors) instead of ErrorResponse. Leave off
    /// for clients that read ErrorResponse (the IronNet Client does).
    /// </summary>
    public bool UseProblemDetails { get; set; }
}
