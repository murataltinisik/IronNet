namespace IronNet.Core.Caching;

/// <summary>
/// The user's status as cached in Redis at login time, checked on every
/// subsequent request without hitting the database.
/// </summary>
public class UserStatusCacheEntry
{
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
}