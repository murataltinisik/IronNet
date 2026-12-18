namespace IronNet.Core.Mail;

/// <summary>
/// Represents an email to be sent, including recipients, content,
/// and optional attachments. Provider-agnostic — works the same
/// whether the underlying implementation uses SMTP, SendGrid, etc.
/// </summary>
public class SmtpMailMessage
{
    /// <summary>Primary recipients of the email.</summary>
    public List<string> To { get; set; } = [];

    /// <summary>Carbon-copy recipients.</summary>
    public List<string> Cc { get; set; } = [];

    /// <summary>Blind carbon-copy recipients.</summary>
    public List<string> Bcc { get; set; } = [];

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    /// <summary>
    /// Whether <see cref="Body"/> should be interpreted as HTML.
    /// If <c>false</c>, the body is sent as plain text.
    /// </summary>
    public bool IsHtml { get; set; } = true;

    /// <summary>
    /// Plain-text alternative sent with an HTML body (multipart/alternative).
    /// Ignored when IsHtml is false (Body is the text then).
    /// </summary>
    public string? TextBody { get; set; }

    /// <summary>Files to attach to the email.</summary>
    public List<SmtpMailAttachment> Attachments { get; set; } = [];
}