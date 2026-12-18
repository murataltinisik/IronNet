using System.Net;
using IronNet.Core.Interfaces;
using IronNet.Core.Mail;

namespace IronNet.Notifications;

/// <summary>
/// E-mail channel: the message's template through ITemplatedMailService, or a
/// plain HTML mail built from title, body and link through IMailService.
/// </summary>
public sealed class EmailNotificationChannel(IMailService? mail = null, ITemplatedMailService? templates = null) : INotificationChannel
{
    public NotificationChannels Channel => NotificationChannels.Email;

    public async Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recipient.Email)) return;

        if (!string.IsNullOrEmpty(message.EmailTemplate) && templates is not null)
        {
            await templates.SendAsync(new TemplatedMail
            {
                To = [recipient.Email],
                Template = message.EmailTemplate,
                Language = recipient.Language,
                Model = new Dictionary<string, object?>
                {
                    ["Title"] = message.Title,
                    ["Body"] = message.Body,
                    ["Link"] = message.Link,
                    ["Data"] = message.Data
                }
            }, cancellationToken);
            return;
        }

        if (mail is null) throw new InvalidOperationException("The e-mail channel needs IMailService (IronNet.Mail.Smtp) or a template with ITemplatedMailService.");

        string html = $"<p>{WebUtility.HtmlEncode(message.Body ?? message.Title)}</p>";
        if (!string.IsNullOrEmpty(message.Link) && Uri.TryCreate(message.Link, UriKind.Absolute, out var link) && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp))
            html += $"<p><a href=\"{WebUtility.HtmlEncode(link.AbsoluteUri)}\">{WebUtility.HtmlEncode(link.AbsoluteUri)}</a></p>";

        await mail.SendAsync(new SmtpMailMessage
        {
            To = [recipient.Email],
            Subject = message.Title,
            Body = html,
            TextBody = string.IsNullOrEmpty(message.Link) ? message.Body ?? message.Title : $"{message.Body ?? message.Title}\n\n{message.Link}"
        }, cancellationToken);
    }
}
