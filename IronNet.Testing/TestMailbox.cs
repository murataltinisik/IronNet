using System.Collections.Concurrent;
using IronNet.Core.Interfaces;
using IronNet.Core.Mail;

namespace IronNet.Testing;

/// <summary>
/// Captures mails instead of sending them, for both IMailService and
/// ITemplatedMailService. Templated mails are not rendered: the test checks
/// which template went to whom with which model, which is what the handler decides.
/// </summary>
public sealed class TestMailbox : IMailService, ITemplatedMailService
{
    private readonly ConcurrentQueue<SmtpMailMessage> _sent = new();
    private readonly ConcurrentQueue<TemplatedMail> _templated = new();
    private readonly ConcurrentQueue<(TemplatedMail Mail, DateTimeOffset? SendAt)> _queued = new();

    /// <summary>Plain mails, in the order they were sent (bulk mails appear once per recipient).</summary>
    public IReadOnlyList<SmtpMailMessage> Sent => _sent.ToArray();

    /// <summary>Templated mails sent right away.</summary>
    public IReadOnlyList<TemplatedMail> SentTemplates => _templated.ToArray();

    /// <summary>Templated mails queued for later delivery, with the requested time.</summary>
    public IReadOnlyList<(TemplatedMail Mail, DateTimeOffset? SendAt)> QueuedTemplates => _queued.ToArray();

    /// <summary>Every address that received anything (To, Cc, Bcc; plain and templated, sent or queued).</summary>
    public IEnumerable<string> Recipients =>
        Sent.SelectMany(m => m.To.Concat(m.Cc).Concat(m.Bcc))
            .Concat(SentTemplates.Concat(QueuedTemplates.Select(q => q.Mail)).SelectMany(m => m.To.Concat(m.Cc).Concat(m.Bcc)));

    /// <summary>Mails of any kind addressed to <paramref name="address"/>, case-insensitive.</summary>
    public int CountTo(string address) => Recipients.Count(r => string.Equals(r, address, StringComparison.OrdinalIgnoreCase));

    public void Clear()
    {
        _sent.Clear();
        _templated.Clear();
        _queued.Clear();
    }

    public Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public Task<BulkSmtpMailResult> SendBulkAsync(IEnumerable<string> recipients, string subject, string body, int batchSize = 20,
        TimeSpan? delayBetweenBatches = null, bool isHtml = true, CancellationToken cancellationToken = default)
    {
        int count = 0;
        foreach (string recipient in recipients)
        {
            _sent.Enqueue(new SmtpMailMessage { To = [recipient], Subject = subject, Body = body, IsHtml = isHtml });
            count++;
        }
        return Task.FromResult(new BulkSmtpMailResult { TotalRecipients = count, SuccessCount = count });
    }

    /// <summary>Returns the template name as subject and the model's text as body; no template files are read.</summary>
    public Task<RenderedMail> RenderAsync(string template, object? model, string? language = null, CancellationToken cancellationToken = default)
        => Task.FromResult(new RenderedMail(template, model?.ToString() ?? string.Empty, model?.ToString() ?? string.Empty));

    public Task SendAsync(TemplatedMail mail, CancellationToken cancellationToken = default)
    {
        _templated.Enqueue(mail);
        return Task.CompletedTask;
    }

    public Task<Guid> QueueAsync(TemplatedMail mail, DateTimeOffset? sendAt = null, CancellationToken cancellationToken = default)
    {
        _queued.Enqueue((mail, sendAt));
        return Task.FromResult(Guid.NewGuid());
    }
}
