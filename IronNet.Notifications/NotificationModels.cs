namespace IronNet.Notifications;

/// <summary>Where a notification goes. Combine with <c>|</c>.</summary>
[Flags]
public enum NotificationChannels
{
    None = 0,
    InApp = 1,
    Email = 2,
    Sms = 4,
    Push = 8,
    All = InApp | Email | Sms | Push
}

/// <summary>What to send. One message can go to many users.</summary>
public class NotificationMessage
{
    /// <summary>Stable kind of the notification ("order.shipped"); preferences are kept per type.</summary>
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    /// <summary>Where the client navigates when the notification is clicked.</summary>
    public string? Link { get; set; }
    /// <summary>Extra values for the client and for templates.</summary>
    public Dictionary<string, string> Data { get; set; } = [];
    public NotificationChannels Channels { get; set; } = NotificationChannels.InApp;
    /// <summary>Security and legal notices: sent even when the user turned the type off.</summary>
    public bool Mandatory { get; set; }
    /// <summary>Mail template (IronNet.Mail.Templates) for the e-mail channel; without one a plain mail is built from title, body and link.</summary>
    public string? EmailTemplate { get; set; }
}

/// <summary>A stored in-app notification.</summary>
public class NotificationRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string? Link { get; set; }
    /// <summary>JSON of <see cref="NotificationMessage.Data"/>.</summary>
    public string? Data { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

/// <summary>A user's choice for one notification type; type "*" applies to every type.</summary>
public class NotificationPreference
{
    public string UserId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public NotificationChannels Disabled { get; set; }
}

/// <summary>What the client receives in lists and in real time.</summary>
public sealed record NotificationItem(
    Guid Id, string Type, string Title, string? Body, string? Link,
    IReadOnlyDictionary<string, string> Data, DateTime CreatedAt, DateTime? ReadAt);

/// <summary>Contact details of a user for the external channels; resolved by the application.</summary>
public class NotificationRecipient
{
    public string UserId { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    /// <summary>Device tokens for push (FCM/APNs).</summary>
    public List<string> PushTokens { get; set; } = [];
    /// <summary>Language of templates and texts sent to this user.</summary>
    public string? Language { get; set; }
}

public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, int UnreadCount, bool HasMore);
