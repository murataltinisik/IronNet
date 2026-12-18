using System.Text.Json;
using IronNet.Core.Jobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Notifications;

public class NotificationService(
    INotificationStore store,
    IOptions<NotificationOptions> options,
    NotificationDelivery delivery,
    INotificationRealtime? realtime = null,
    IBackgroundJobQueue? jobs = null,
    TimeProvider? clock = null,
    ILogger<NotificationService>? logger = null) : INotificationService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private static readonly NotificationChannels External = NotificationChannels.All & ~NotificationChannels.InApp;

    public async Task SendAsync(NotificationMessage message, IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message.Type);
        var users = userIds.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct().ToList();
        if (users.Count == 0) return;

        var preferences = message.Mandatory ? [] : await store.GetPreferencesAsync(users, cancellationToken);
        var now = _clock.GetUtcNow().UtcDateTime;
        string? data = message.Data.Count == 0 ? null : JsonSerializer.Serialize(message.Data);

        var inApp = new List<NotificationRecord>();
        var external = new List<(string UserId, NotificationChannels Channels)>();

        foreach (var user in users)
        {
            var disabled = preferences.Where(p => p.UserId == user && (p.Type == message.Type || p.Type == "*"))
                .Aggregate(NotificationChannels.None, (all, p) => all | p.Disabled);
            var channels = message.Channels & ~disabled;

            if (channels.HasFlag(NotificationChannels.InApp))
                inApp.Add(new NotificationRecord
                {
                    UserId = user, Type = message.Type, Title = message.Title, Body = message.Body,
                    Link = message.Link, Data = data, CreatedAt = now
                });

            if ((channels & External) != 0) external.Add((user, channels & External));
        }

        if (inApp.Count > 0)
        {
            await store.AddAsync(inApp, cancellationToken);
            if (realtime is not null)
                foreach (var record in inApp)
                    await PushAsync(record, cancellationToken);
        }

        foreach (var (user, channels) in external)
        {
            if (jobs is not null && options.Value.QueueExternalChannels)
            {
                await jobs.EnqueueAsync(new NotificationDeliveryJob(user, channels, message), cancellationToken: cancellationToken);
                continue;
            }

            try { await delivery.DeliverAsync(user, channels, message, cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Inline delivery must not fail the request that already stored the in-app notification.
                _logger.LogError(ex, "Notification {Type} could not be delivered to user {UserId}", message.Type, user);
            }
        }
    }

    public async Task<NotificationPage> ListAsync(string userId, bool unreadOnly = false, int take = 20, Guid? before = null, CancellationToken cancellationToken = default)
    {
        take = Math.Clamp(take, 1, options.Value.MaxPageSize);
        // One extra row tells whether there is a next page without a COUNT.
        var records = await store.ListAsync(userId, unreadOnly, take + 1, before, cancellationToken);
        int unread = await store.UnreadCountAsync(userId, cancellationToken);
        return new NotificationPage(records.Take(take).Select(ToItem).ToList(), unread, records.Count > take);
    }

    public Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken = default)
        => store.UnreadCountAsync(userId, cancellationToken);

    public async Task<int> MarkReadAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
        => await ChangedAsync(userId, await store.MarkReadAsync(userId, ids.ToList(), _clock.GetUtcNow().UtcDateTime, cancellationToken), cancellationToken);

    public async Task<int> MarkAllReadAsync(string userId, CancellationToken cancellationToken = default)
        => await ChangedAsync(userId, await store.MarkReadAsync(userId, null, _clock.GetUtcNow().UtcDateTime, cancellationToken), cancellationToken);

    public async Task<int> DeleteAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
        => await ChangedAsync(userId, await store.DeleteAsync(userId, ids.ToList(), cancellationToken), cancellationToken);

    public Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(string userId, CancellationToken cancellationToken = default)
        => store.GetPreferencesAsync([userId], cancellationToken);

    public Task SetPreferenceAsync(string userId, string type, NotificationChannels disabled, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        return store.SetPreferenceAsync(new NotificationPreference { UserId = userId, Type = type, Disabled = disabled }, cancellationToken);
    }

    public Task<int> PurgeAsync(TimeSpan age, CancellationToken cancellationToken = default)
        => store.PurgeAsync(_clock.GetUtcNow().UtcDateTime - age, cancellationToken);

    public static NotificationItem ToItem(NotificationRecord r) => new(
        r.Id, r.Type, r.Title, r.Body, r.Link,
        r.Data is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(r.Data) ?? [],
        r.CreatedAt, r.ReadAt);

    private async Task PushAsync(NotificationRecord record, CancellationToken cancellationToken)
    {
        try
        {
            int unread = await store.UnreadCountAsync(record.UserId, cancellationToken);
            await realtime!.NotifyAsync(record.UserId, ToItem(record), unread, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The notification is stored; a client that missed the push sees it on its next list.
            _logger.LogWarning(ex, "Real-time notification to user {UserId} failed", record.UserId);
        }
    }

    private async Task<int> ChangedAsync(string userId, int changed, CancellationToken cancellationToken)
    {
        // Other tabs and devices of the user update their badge.
        if (changed > 0 && realtime is not null)
        {
            try { await realtime.UnreadChangedAsync(userId, await store.UnreadCountAsync(userId, cancellationToken), cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Unread count push failed"); }
        }
        return changed;
    }
}
