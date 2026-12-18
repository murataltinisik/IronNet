using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Mail;

namespace IronNet.Mail.Templates;

/// <summary>Background job created by ITemplatedMailService.QueueAsync.</summary>
public sealed class SendTemplatedMailJob : IBackgroundJob
{
    public List<string> To { get; set; } = [];
    public List<string> Cc { get; set; } = [];
    public List<string> Bcc { get; set; } = [];
    public string Template { get; set; } = string.Empty;
    public string? Language { get; set; }

    /// <summary>The model as JSON, so the job stays serializable whatever the model type was.</summary>
    public string? ModelJson { get; set; }
}

/// <summary>Renders and sends a queued mail; an SMTP failure makes the job retry.</summary>
public sealed class SendTemplatedMailJobHandler(ITemplatedMailService mailService) : IBackgroundJobHandler<SendTemplatedMailJob>
{
    public Task ExecuteAsync(SendTemplatedMailJob job, CancellationToken cancellationToken)
        => mailService.SendAsync(new TemplatedMail
        {
            To = job.To,
            Cc = job.Cc,
            Bcc = job.Bcc,
            Template = job.Template,
            Language = job.Language,
            Model = job.ModelJson is null ? null : JsonDocument.Parse(job.ModelJson).RootElement
        }, cancellationToken);
}
