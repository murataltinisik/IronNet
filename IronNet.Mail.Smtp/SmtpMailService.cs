using IronNet.Core.Interfaces;
using IronNet.Core.Mail;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace IronNet.Mail.Smtp;

/// <summary>Sends mail through an SMTP server with MailKit.</summary>
public class SmtpMailService : IMailService
{
    private readonly SmtpOptions _options;

    public SmtpMailService(IOptions<SmtpOptions> options)
    {
        _options = options.Value;
    }

    public async Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default)
    {
        var mimeMessage = BuildMessage(message);

        using var client = await ConnectAsync(cancellationToken);
        await client.SendAsync(mimeMessage, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    /// <summary>
    /// Sends one message per recipient (recipients never see each other),
    /// reusing a single SMTP connection per batch instead of connecting once
    /// per mail. A failed recipient is recorded and the batch continues; if
    /// the connection itself drops, it is reopened for the next recipient.
    /// </summary>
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
        var delay = delayBetweenBatches ?? TimeSpan.FromSeconds(2);
        var batches = recipientList.Chunk(Math.Max(1, batchSize)).ToList();

        for (int i = 0; i < batches.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SmtpClient? client = null;

            try
            {
                foreach (var recipient in batches[i])
                {
                    try
                    {
                        if (client is null || !client.IsConnected)
                        {
                            client?.Dispose();
                            client = await ConnectAsync(cancellationToken);
                        }

                        var message = BuildMessage(new SmtpMailMessage
                        {
                            To = { recipient },
                            Subject = subject,
                            Body = body,
                            IsHtml = isHtml
                        });

                        await client.SendAsync(message, cancellationToken);
                        result.SuccessCount++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result.Failures.Add(new BulkSmtpMailFailure
                        {
                            Recipient = recipient,
                            ErrorMessage = ex.Message
                        });
                    }
                }
            }
            finally
            {
                if (client is { IsConnected: true })
                    await client.DisconnectAsync(true, CancellationToken.None);
                client?.Dispose();
            }

            if (i < batches.Count - 1)
            {
                await Task.Delay(delay, cancellationToken);
            }
        }

        return result;
    }

    private async Task<SmtpClient> ConnectAsync(CancellationToken cancellationToken)
    {
        var client = new SmtpClient { Timeout = _options.TimeoutSeconds * 1000 };

        try
        {
            var security = !_options.UseSsl
                ? SecureSocketOptions.None
                : _options.Port == 465
                    ? SecureSocketOptions.SslOnConnect
                    : SecureSocketOptions.StartTls;

            await client.ConnectAsync(_options.Host, _options.Port, security, cancellationToken);

            if (!string.IsNullOrEmpty(_options.Username))
                await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private MimeMessage BuildMessage(SmtpMailMessage message)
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
            // An HTML mail may carry a plain-text alternative: spam filters score
            // HTML-only mail worse and some clients show only text.
            TextBody = !message.IsHtml ? message.Body : message.TextBody
        };

        foreach (var attachment in message.Attachments)
        {
            bodyBuilder.Attachments.Add(
                attachment.FileName,
                attachment.Content,
                ContentType.Parse(attachment.ContentType));
        }

        mimeMessage.Body = bodyBuilder.ToMessageBody();
        return mimeMessage;
    }
}
