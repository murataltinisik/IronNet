using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace IronNet.Notifications;

/// <summary>
/// Clients connect here and receive "notification" (item, unreadCount) and
/// "unread" (unreadCount). Nothing is called on the hub: reading and deleting
/// go through the application's API so they pass the IronNet pipeline.
/// </summary>
[Authorize]
public sealed class NotificationHub : Hub;

/// <summary>Maps connections to users by the same claim ICurrentUserService reads.</summary>
public sealed class NotificationUserIdProvider(IOptions<NotificationOptions> options) : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection)
        => connection.User?.FindFirst(options.Value.UserIdClaim)?.Value;
}

public sealed class SignalRNotificationRealtime(IHubContext<NotificationHub> hub) : INotificationRealtime
{
    public Task NotifyAsync(string userId, NotificationItem item, int unreadCount, CancellationToken cancellationToken)
        => hub.Clients.User(userId).SendAsync("notification", item, unreadCount, cancellationToken);

    public Task UnreadChangedAsync(string userId, int unreadCount, CancellationToken cancellationToken)
        => hub.Clients.User(userId).SendAsync("unread", unreadCount, cancellationToken);
}
