namespace IronNet.Notifications;

/// <summary>For tests and single-instance demos: lost on restart.</summary>
public sealed class InMemoryNotificationStore : INotificationStore
{
    private readonly List<NotificationRecord> _records = [];
    private readonly Dictionary<(string, string), NotificationPreference> _preferences = [];
    private readonly Lock _lock = new();

    public Task AddAsync(IReadOnlyList<NotificationRecord> records, CancellationToken cancellationToken)
    {
        lock (_lock) _records.AddRange(records);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<NotificationRecord>> ListAsync(string userId, bool unreadOnly, int take, Guid? before, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var mine = _records.Where(r => r.UserId == userId && (!unreadOnly || r.ReadAt == null))
                .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).ToList();
            if (before is { } id)
            {
                int index = mine.FindIndex(r => r.Id == id);
                mine = index < 0 ? [] : mine.Skip(index + 1).ToList();
            }
            return Task.FromResult<IReadOnlyList<NotificationRecord>>(mine.Take(take).ToList());
        }
    }

    public Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_records.Count(r => r.UserId == userId && r.ReadAt == null));
    }

    public Task<int> MarkReadAsync(string userId, IReadOnlyCollection<Guid>? ids, DateTime readAt, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var targets = _records.Where(r => r.UserId == userId && r.ReadAt == null && (ids == null || ids.Contains(r.Id))).ToList();
            foreach (var r in targets) r.ReadAt = readAt;
            return Task.FromResult(targets.Count);
        }
    }

    public Task<int> DeleteAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_records.RemoveAll(r => r.UserId == userId && ids.Contains(r.Id)));
    }

    public Task<int> PurgeAsync(DateTime olderThan, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_records.RemoveAll(r => r.CreatedAt < olderThan));
    }

    public Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<NotificationPreference>>(_preferences.Values.Where(p => userIds.Contains(p.UserId)).ToList());
    }

    public Task SetPreferenceAsync(NotificationPreference preference, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (preference.Disabled == NotificationChannels.None) _preferences.Remove((preference.UserId, preference.Type));
            else _preferences[(preference.UserId, preference.Type)] = preference;
        }
        return Task.CompletedTask;
    }
}
