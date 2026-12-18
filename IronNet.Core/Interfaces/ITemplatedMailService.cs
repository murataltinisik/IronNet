using IronNet.Core.Mail;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Sends mails from templates (IronNet.Mail.Templates). Templates live in
/// files per language, so wording and design change without a deploy of code.
/// </summary>
public interface ITemplatedMailService
{
    /// <summary>Renders the template without sending it (previews, tests).</summary>
    Task<RenderedMail> RenderAsync(string template, object? model, string? language = null, CancellationToken cancellationToken = default);

    /// <summary>Renders and sends now; SMTP failures surface to the caller.</summary>
    Task SendAsync(TemplatedMail mail, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues the mail as a background job (requires AddIronNetBackgroundJobs):
    /// the request does not wait for SMTP and failed sends are retried.
    /// Returns the job id.
    /// </summary>
    Task<Guid> QueueAsync(TemplatedMail mail, DateTimeOffset? sendAt = null, CancellationToken cancellationToken = default);
}
