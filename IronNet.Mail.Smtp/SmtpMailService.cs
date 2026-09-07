using IronNet.Core.Interfaces;
using IronNet.Core.Mail;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace IronNet.Mail.Smtp;

public class SmtpMailService : IMailService
{
    private readonly SmtpOptions _options;

    public SmtpMailService(IOptions<SmtpOptions> options)
    {
        _options = options.Value;
    }

    public async Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default)
    {
        var mimeMessage = new MimeMessage();
        mimeMessage.From.Add(new MailboxAddress(_options.FromName, _options.FromEmail));

        foreach (var to in message.To)
            mimeMessage.To.Add(MailboxAddress.Parse(to));

        foreach (var cc in message.Cc)
            mimeMessage.Cc.Add(MailboxAddress.Parse(cc));

        foreach (var bcc in message.Bcc)
            mimeMessage.Bcc.Add(MailboxAddress.Parse(bcc));

        mimeMessage.Subject = message.Subject;

        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = message.IsHtml ? message.Body : null,
            TextBody = !message.IsHtml ? message.Body : null
        };

        foreach (var attachment in message.Attachments)
        {
            bodyBuilder.Attachments.Add(
                attachment.FileName,
                attachment.Content,
                ContentType.Parse(attachment.ContentType)); // MimeKit.ContentType (using MimeKit; sayesinde netleşiyor)
        }

        mimeMessage.Body = bodyBuilder.ToMessageBody();

        using var client = new SmtpClient();

        await client.ConnectAsync(
            _options.Host,
            _options.Port,
            _options.UseSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
            cancellationToken);

        await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);
        await client.SendAsync(mimeMessage, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
    
    public async Task<BulkSmtpMailResult> SendBulkAsync(
    IEnumerable<string> recipients,
    string subject,
    string body,
    int batchSize = 20,
    TimeSpan? delayBetweenBatches = null,
    bool isHtml = true,
    CancellationToken cancellationToken = default)
{
    var recipientList = recipients.ToList();
    var result = new BulkSmtpMailResult { TotalRecipients = recipientList.Count };

    // Default delay between batches if none specified, to avoid hammering
    // the SMTP server with back-to-back connections.
    var delay = delayBetweenBatches ?? TimeSpan.FromSeconds(2);

    // Split the full recipient list into fixed-size chunks (e.g. 20 at a time).
    var batches = recipientList
        .Select((email, index) => new { email, index })
        .GroupBy(x => x.index / batchSize)
        .Select(g => g.Select(x => x.email).ToList())
        .ToList();

    foreach (var batch in batches)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var recipient in batch)
        {
            try
            {
                var message = new SmtpMailMessage
                {
                    To = { recipient },
                    Subject = subject,
                    Body = body,
                    IsHtml = isHtml
                };

                await SendAsync(message, cancellationToken);
                result.SuccessCount++;
            }
            catch (Exception ex)
            {
                // A single recipient's failure is recorded but does not
                // stop the rest of the batch or subsequent batches.
                result.Failures.Add(new BulkSmtpMailFailure
                {
                    Recipient = recipient,
                    ErrorMessage = ex.Message
                });
            }
        }

        // Wait before moving to the next batch, but skip the delay after
        // the very last batch since there's nothing left to send.
        if (batch != batches.Last())
        {
            await Task.Delay(delay, cancellationToken);
        }
    }

    return result;
}
}