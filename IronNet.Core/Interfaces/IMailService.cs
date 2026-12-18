
using IronNet.Core.Mail;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a technology-agnostic contract for sending emails, allowing
/// the underlying provider (SMTP, SendGrid, etc.) to be swapped without
/// affecting consuming code.
/// </summary>
public interface IMailService
{
    /// <summary>
    /// Sends the given email message, including any recipients (To/Cc/Bcc)
    /// and attachments specified on it.
    /// </summary>
    Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Sends the same email to a large list of recipients by splitting them
    /// into smaller batches, with a configurable delay between each batch
    /// to avoid triggering provider rate limits or spam filters. A failure
    /// in one batch is recorded in the returned result and does not prevent
    /// subsequent batches from being sent.
    /// </summary>
    /// <param name="recipients">The full list of recipient email addresses.</param>
    /// <param name="subject">The email subject, shared across all recipients.</param>
    /// <param name="body">The email body, shared across all recipients.</param>
    /// <param name="batchSize">The number of recipients per batch.</param>
    /// <param name="delayBetweenBatches">The delay to wait between sending each batch.</param>
    /// <param name="isHtml">Whether the body should be interpreted as HTML.</param>
    /// <param name="cancellationToken">A token to cancel the entire operation.</param>
    /// <returns>
    /// A <see cref="BulkSmtpMailResult"/> summarizing how many recipients
    /// succeeded and which ones failed, along with their error messages.
    /// </returns>
    Task<BulkSmtpMailResult> SendBulkAsync(
        IEnumerable<string> recipients,
        string subject,
        string body,
        int batchSize = 20,
        TimeSpan? delayBetweenBatches = null,
        bool isHtml = true,
        CancellationToken cancellationToken = default);
}