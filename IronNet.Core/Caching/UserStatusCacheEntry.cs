namespace IronNet.Core.Caching;

/// <summary>
/// The user's status as cached in Redis at login time, checked on every
/// subsequent request without hitting the database.
/// </summary>
public class UserStatusCacheEntry
{
    public Guid UserId { get; set; }
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
    public Guid LoginHistoryId { get; set; }
}