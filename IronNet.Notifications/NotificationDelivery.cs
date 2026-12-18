using IronNet.Core.Jobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IronNet.Notifications;

/// <summary>External channels of one notification for one user, delivered by the background job runner.</summary>
public sealed record NotificationDeliveryJob(string UserId, NotificationChannels Channels, NotificationMessage Message) : IBackgroundJob;

/// <summary>Resolves the recipient and calls every registered channel the notification asks for.</summary>
public class NotificationDelivery(
    IEnumerable<INotificationChannel> channels,
    INotificationRecipientResolver? recipients = null,
    ILogger<NotificationDelivery>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task DeliverAsync(string userId, NotificationChannels wanted, NotificationMessage message, CancellationToken cancellationToken)
    {
        if (recipients is null)
        {
            _logger.LogWarning("No INotificationRecipientResolver is registered; {Channels} of {Type} skipped", wanted, message.Type);
            return;
        }

        var recipient = await recipients.ResolveAsync(userId, cancellationToken);
        if (recipient is null) return;

        List<Exception> errors = [];
        foreach (var channel in channels.Where(c => wanted.HasFlag(c.Channel)))
        {
            try { await channel.DeliverAsync(message, recipient, cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add(ex); }
        }

        // One failing channel does not stop the others; the job is retried as a whole
        // only when something failed (channels should tolerate a repeat).
        if (errors.Count > 0) throw new AggregateException($"Notification {message.Type} delivery failed for user {userId}.", errors);
    }
}

public sealed class NotificationDeliveryJobHandler(NotificationDelivery delivery) : IBackgroundJobHandler<NotificationDeliveryJob>
{
    public Task ExecuteAsync(NotificationDeliveryJob job, CancellationToken cancellationToken)
        => delivery.DeliverAsync(job.UserId, job.Channels, job.Message, cancellationToken);
}
