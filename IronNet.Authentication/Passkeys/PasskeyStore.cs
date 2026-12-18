using Microsoft.EntityFrameworkCore;

namespace IronNet.Authentication.Passkeys;

public interface IPasskeyStore
{
    Task<PasskeyCredential?> FindAsync(byte[] credentialId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken);
    Task AddAsync(PasskeyCredential credential, CancellationToken cancellationToken);
    Task UpdateAsync(PasskeyCredential credential, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken);
}

public sealed class EfPasskeyStore<TContext>(TContext context) : IPasskeyStore where TContext : DbContext
{
    private DbSet<PasskeyCredential> Credentials => context.Set<PasskeyCredential>();

    public Task<PasskeyCredential?> FindAsync(byte[] credentialId, CancellationToken cancellationToken)
        => Credentials.FirstOrDefaultAsync(c => c.CredentialId == credentialId, cancellationToken);

    public async Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken)
        => await Credentials.AsNoTracking().Where(c => c.UserId == userId).OrderBy(c => c.CreatedAt).ToListAsync(cancellationToken);

    public async Task AddAsync(PasskeyCredential credential, CancellationToken cancellationToken)
    {
        Credentials.Add(credential);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(PasskeyCredential credential, CancellationToken cancellationToken)
    {
        if (context.Entry(credential).State == EntityState.Detached) Credentials.Update(credential);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken)
    {
        var credential = await Credentials.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);
        if (credential is null) return false;
        Credentials.Remove(credential);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed class InMemoryPasskeyStore : IPasskeyStore
{
    private readonly List<PasskeyCredential> _items = [];
    private readonly Lock _lock = new();

    public Task<PasskeyCredential?> FindAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_items.FirstOrDefault(c => c.CredentialId.AsSpan().SequenceEqual(credentialId)));
    }

    public Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult<IReadOnlyList<PasskeyCredential>>(_items.Where(c => c.UserId == userId).ToList());
    }

    public Task AddAsync(PasskeyCredential credential, CancellationToken cancellationToken)
    {
        lock (_lock) _items.Add(credential);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(PasskeyCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_items.RemoveAll(c => c.Id == id && c.UserId == userId) > 0);
    }
}
