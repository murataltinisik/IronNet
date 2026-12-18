namespace IronNet.Notifications;

/// <summary>Sends notifications and serves the user's notification center.</summary>
public interface INotificationService
{
    /// <summary>
    /// Stores the in-app notification, pushes it in real time and hands the
    /// external channels to the background job queue (or delivers them right
    /// away when no queue is registered). Users' preferences are applied.
    /// </summary>
    Task SendAsync(NotificationMessage message, IEnumerable<string> userIds, CancellationToken cancellationToken = default);

    /// <summary>Newest first; pass the last item's id as <paramref name="before"/> for the next page.</summary>
    Task<NotificationPage> ListAsync(string userId, bool unreadOnly = false, int take = 20, Guid? before = null, CancellationToken cancellationToken = default);
    Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken = default);
    /// <summary>Marks the user's own notifications read; ids of other users are ignored.</summary>
    Task<int> MarkReadAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default);
    Task<int> MarkAllReadAsync(string userId, CancellationToken cancellationToken = default);
    Task<int> DeleteAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>Channels the user turned off, per type ("*" = every type).</summary>
    Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(string userId, CancellationToken cancellationToken = default);
    Task SetPreferenceAsync(string userId, string type, NotificationChannels disabled, CancellationToken cancellationToken = default);

    /// <summary>Deletes notifications older than <paramref name="age"/>; call from a recurring job.</summary>
    Task<int> PurgeAsync(TimeSpan age, CancellationToken cancellationToken = default);
}

/// <summary>Persistence of notifications and preferences (EF Core or in memory).</summary>
public interface INotificationStore
{
    Task AddAsync(IReadOnlyList<NotificationRecord> records, CancellationToken cancellationToken);
    Task<IReadOnlyList<NotificationRecord>> ListAsync(string userId, bool unreadOnly, int take, Guid? before, CancellationToken cancellationToken);
    Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken);
    Task<int> MarkReadAsync(string userId, IReadOnlyCollection<Guid>? ids, DateTime readAt, CancellationToken cancellationToken);
    Task<int> DeleteAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
    Task<int> PurgeAsync(DateTime olderThan, CancellationToken cancellationToken);
    Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken);
    Task SetPreferenceAsync(NotificationPreference preference, CancellationToken cancellationToken);
}

/// <summary>Looks up e-mail, phone, push tokens and language of users. Implemented by the application.</summary>
public interface INotificationRecipientResolver
{
    Task<NotificationRecipient?> ResolveAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>An external delivery channel (e-mail, SMS, push). Throw to have the job retried.</summary>
public interface INotificationChannel
{
    NotificationChannels Channel { get; }
    Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken);
}

/// <summary>Pushes new notifications and unread counts to connected clients (SignalR).</summary>
public interface INotificationRealtime
{
    Task NotifyAsync(string userId, NotificationItem item, int unreadCount, CancellationToken cancellationToken);
    Task UnreadChangedAsync(string userId, int unreadCount, CancellationToken cancellationToken);
}
