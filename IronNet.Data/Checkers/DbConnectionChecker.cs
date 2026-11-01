using IronNet.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Checkers;

/// <summary>
/// EF Core implementation of <see cref="IDbConnectionChecker"/>.
/// Uses <see cref="DatabaseFacade.CanConnectAsync"/> to verify connectivity.
/// </summary>
public class DbConnectionChecker<TContext> : IDbConnectionChecker where TContext : DbContext
{
    private readonly TContext _context;

    public DbConnectionChecker(TContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public async Task<bool> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _context.Database.CanConnectAsync(cancellationToken);
        }
        catch
        {
            return false;
        }
    }
}