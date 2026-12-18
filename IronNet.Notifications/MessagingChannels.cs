using IronNet.Core.Messaging;

namespace IronNet.Notifications;

/// <summary>Text message channel over the registered ISmsSender (Netgsm, İleti Merkezi, Twilio…).</summary>
public sealed class SmsNotificationChannel(ISmsSender sms) : INotificationChannel
{
    public NotificationChannels Channel => NotificationChannels.Sms;

    public async Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recipient.PhoneNumber)) return;
        string text = string.IsNullOrEmpty(message.Body) ? message.Title : $"{message.Title}: {message.Body}";
        await sms.SendAsync(new SmsMessage(recipient.PhoneNumber, text), cancellationToken);
    }
}

/// <summary>Removes push tokens the provider reported as dead (uninstalled app, expired token).</summary>
public interface IPushTokenCleanup
{
    Task RemoveAsync(string userId, IReadOnlyList<string> tokens, CancellationToken cancellationToken);
}

/// <summary>Push channel over the registered IPushSender (FCM).</summary>
public sealed class PushNotificationChannel(IPushSender push, IPushTokenCleanup? cleanup = null) : INotificationChannel
{
    public NotificationChannels Channel => NotificationChannels.Push;

    public async Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken)
    {
        if (recipient.PushTokens.Count == 0) return;

        var data = new Dictionary<string, string>(message.Data) { ["type"] = message.Type };
        if (!string.IsNullOrEmpty(message.Link)) data["link"] = message.Link;

        var result = await push.SendAsync(new PushMessage
        {
            Tokens = recipient.PushTokens, Title = message.Title, Body = message.Body, Data = data, Link = message.Link
        }, cancellationToken);

        if (result.InvalidTokens.Count > 0 && cleanup is not null)
            await cleanup.RemoveAsync(recipient.UserId, result.InvalidTokens, cancellationToken);
    }
}
