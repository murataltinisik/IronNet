<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Notifications

## Registration

- `IServiceCollection AddIronNetNotifications(this IServiceCollection services, IConfiguration? configuration, Action<NotificationBuilder>? configure = null)`: services.AddIronNetNotifications(configuration, n => n .UseEntityFramework<AppDbContext>() .UseSignalR() .AddEmail() .UseRecipients<UserRecipients>()); Without UseEntityFramework notifications are kept in memory.
- `IEndpointConventionBuilder MapIronNetNotifications(this IEndpointRouteBuilder endpoints, string pattern = "/hubs/notifications")`: Maps the SignalR hub (default "/hubs/notifications").
- `ModelBuilder ApplyIronNetNotifications(this ModelBuilder modelBuilder)`: Maps the "Notifications" and "NotificationPreferences" tables. Add a migration afterwards.

## `INotificationService`

Sends notifications and serves the user's notification center.

- `Task SendAsync(NotificationMessage message, IEnumerable<string> userIds, CancellationToken cancellationToken = default)`: Stores the in-app notification, pushes it in real time and hands the external channels to the background job queue (or delivers them right away when no queue is registered). Users' preferences are applied.
- `Task<NotificationPage> ListAsync(string userId, bool unreadOnly = false, int take = 20, Guid? before = null, CancellationToken cancellationToken = default)`: Newest first; pass the last item's id as `before` for the next page.
- `Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken = default)`
- `Task<int> MarkReadAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default)`: Marks the user's own notifications read; ids of other users are ignored.
- `Task<int> MarkAllReadAsync(string userId, CancellationToken cancellationToken = default)`
- `Task<int> DeleteAsync(string userId, IEnumerable<Guid> ids, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(string userId, CancellationToken cancellationToken = default)`: Channels the user turned off, per type ("*" = every type).
- `Task SetPreferenceAsync(string userId, string type, NotificationChannels disabled, CancellationToken cancellationToken = default)`
- `Task<int> PurgeAsync(TimeSpan age, CancellationToken cancellationToken = default)`: Deletes notifications older than `age`; call from a recurring job.

## `INotificationStore`

Persistence of notifications and preferences (EF Core or in memory).

- `Task AddAsync(IReadOnlyList<NotificationRecord> records, CancellationToken cancellationToken)`
- `Task<IReadOnlyList<NotificationRecord>> ListAsync(string userId, bool unreadOnly, int take, Guid? before, CancellationToken cancellationToken)`
- `Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken)`
- `Task<int> MarkReadAsync(string userId, IReadOnlyCollection<Guid>? ids, DateTime readAt, CancellationToken cancellationToken)`
- `Task<int> DeleteAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)`
- `Task<int> PurgeAsync(DateTime olderThan, CancellationToken cancellationToken)`
- `Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)`
- `Task SetPreferenceAsync(NotificationPreference preference, CancellationToken cancellationToken)`

## `INotificationRecipientResolver`

Looks up e-mail, phone, push tokens and language of users. Implemented by the application.

- `Task<NotificationRecipient?> ResolveAsync(string userId, CancellationToken cancellationToken)`

## `INotificationChannel`

An external delivery channel (e-mail, SMS, push). Throw to have the job retried.

- `NotificationChannels Channel { get; }`
- `Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken)`

## `INotificationRealtime`

Pushes new notifications and unread counts to connected clients (SignalR).

- `Task NotifyAsync(string userId, NotificationItem item, int unreadCount, CancellationToken cancellationToken)`
- `Task UnreadChangedAsync(string userId, int unreadCount, CancellationToken cancellationToken)`

## `IPushTokenCleanup`

Removes push tokens the provider reported as dead (uninstalled app, expired token).

- `Task RemoveAsync(string userId, IReadOnlyList<string> tokens, CancellationToken cancellationToken)`
