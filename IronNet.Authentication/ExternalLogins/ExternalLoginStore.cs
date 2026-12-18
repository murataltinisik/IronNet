using Microsoft.EntityFrameworkCore;

namespace IronNet.Authentication.ExternalLogins;

/// <summary>Links between application users and external accounts.</summary>
public interface IExternalLoginStore
{
    /// <summary>The user linked to this external account (and records the use), or null.</summary>
    Task<string?> FindUserAsync(string provider, string subject, CancellationToken cancellationToken = default);
    /// <summary>Links; refuses (false) when the account is already linked to another user.</summary>
    Task<bool> LinkAsync(string userId, ExternalIdentity identity, CancellationToken cancellationToken = default);
    Task<bool> UnlinkAsync(string userId, string provider, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExternalLoginRecord>> ListAsync(string userId, CancellationToken cancellationToken = default);
}

public sealed class EfExternalLoginStore<TContext>(TContext context, TimeProvider? clock = null) : IExternalLoginStore where TContext : DbContext
{
    private DbSet<ExternalLoginRecord> Logins => context.Set<ExternalLoginRecord>();
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<string?> FindUserAsync(string provider, string subject, CancellationToken cancellationToken = default)
    {
        var login = await Logins.FirstOrDefaultAsync(l => l.Provider == provider && l.Subject == subject, cancellationToken);
        if (login is null) return null;
        login.LastUsedAt = Now;
        await context.SaveChangesAsync(cancellationToken);
        return login.UserId;
    }

    public async Task<bool> LinkAsync(string userId, ExternalIdentity identity, CancellationToken cancellationToken = default)
    {
        var existing = await Logins.FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.Subject == identity.Subject, cancellationToken);
        if (existing is not null) return existing.UserId == userId;

        Logins.Add(new ExternalLoginRecord { Provider = identity.Provider, Subject = identity.Subject, UserId = userId, Email = identity.Email, CreatedAt = Now });
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Linked concurrently by another request.
            return false;
        }
    }

    public async Task<bool> UnlinkAsync(string userId, string provider, CancellationToken cancellationToken = default)
    {
        var login = await Logins.FirstOrDefaultAsync(l => l.UserId == userId && l.Provider == provider, cancellationToken);
        if (login is null) return false;
        Logins.Remove(login);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ExternalLoginRecord>> ListAsync(string userId, CancellationToken cancellationToken = default)
        => await Logins.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.Provider).ToListAsync(cancellationToken);
}
