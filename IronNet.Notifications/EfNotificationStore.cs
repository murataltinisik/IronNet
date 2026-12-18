using Microsoft.EntityFrameworkCore;

namespace IronNet.Notifications;

/// <summary>Stores notifications in the application's DbContext (map with <c>ApplyIronNetNotifications</c>).</summary>
public sealed class EfNotificationStore<TContext>(TContext context) : INotificationStore where TContext : DbContext
{
    private DbSet<NotificationRecord> Records => context.Set<NotificationRecord>();
    private DbSet<NotificationPreference> Preferences => context.Set<NotificationPreference>();
    private bool IsRelational => context.Database.IsRelational();

    public async Task AddAsync(IReadOnlyList<NotificationRecord> records, CancellationToken cancellationToken)
    {
        Records.AddRange(records);
        await context.SaveChangesAsync(cancellationToken);
        // Detached so a later SaveChanges of the application does not touch them again.
        foreach (var r in records) context.Entry(r).State = EntityState.Detached;
    }

    public async Task<IReadOnlyList<NotificationRecord>> ListAsync(string userId, bool unreadOnly, int take, Guid? before, CancellationToken cancellationToken)
    {
        var query = Records.AsNoTracking().Where(r => r.UserId == userId);
        if (unreadOnly) query = query.Where(r => r.ReadAt == null);

        if (before is { } id)
        {
            var anchor = await Records.AsNoTracking().Where(r => r.Id == id && r.UserId == userId)
                .Select(r => new { r.CreatedAt, r.Id }).FirstOrDefaultAsync(cancellationToken);
            if (anchor is null) return [];
            // Keyset on (CreatedAt, Id): stable while new notifications arrive.
            query = query.Where(r => r.CreatedAt < anchor.CreatedAt || (r.CreatedAt == anchor.CreatedAt && r.Id.CompareTo(anchor.Id) < 0));
        }

        return await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(take).ToListAsync(cancellationToken);
    }

    public Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken)
        => Records.CountAsync(r => r.UserId == userId && r.ReadAt == null, cancellationToken);

    public async Task<int> MarkReadAsync(string userId, IReadOnlyCollection<Guid>? ids, DateTime readAt, CancellationToken cancellationToken)
    {
        var query = Records.Where(r => r.UserId == userId && r.ReadAt == null);
        if (ids is not null) query = query.Where(r => ids.Contains(r.Id));

        if (IsRelational)
            return await query.ExecuteUpdateAsync(s => s.SetProperty(r => r.ReadAt, readAt), cancellationToken);

        var list = await query.ToListAsync(cancellationToken);
        foreach (var r in list) r.ReadAt = readAt;
        await context.SaveChangesAsync(cancellationToken);
        return list.Count;
    }

    public async Task<int> DeleteAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => await RemoveAsync(Records.Where(r => r.UserId == userId && ids.Contains(r.Id)), cancellationToken);

    public async Task<int> PurgeAsync(DateTime olderThan, CancellationToken cancellationToken)
        => await RemoveAsync(Records.Where(r => r.CreatedAt < olderThan), cancellationToken);

    public async Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
        => await Preferences.AsNoTracking().Where(p => userIds.Contains(p.UserId)).ToListAsync(cancellationToken);

    public async Task SetPreferenceAsync(NotificationPreference preference, CancellationToken cancellationToken)
    {
        var existing = await Preferences.FirstOrDefaultAsync(p => p.UserId == preference.UserId && p.Type == preference.Type, cancellationToken);
        if (preference.Disabled == NotificationChannels.None)
        {
            if (existing is not null) Preferences.Remove(existing);
        }
        else if (existing is null) Preferences.Add(preference);
        else existing.Disabled = preference.Disabled;

        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> RemoveAsync(IQueryable<NotificationRecord> query, CancellationToken cancellationToken)
    {
        if (IsRelational) return await query.ExecuteDeleteAsync(cancellationToken);

        var list = await query.ToListAsync(cancellationToken);
        Records.RemoveRange(list);
        await context.SaveChangesAsync(cancellationToken);
        return list.Count;
    }
}
