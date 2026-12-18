using IronNet.Core.Common;
using IronNet.Core.Events;
using IronNet.Data.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace IronNet.Data.Interceptors;

/// <summary>
/// Keeps entity metadata correct no matter how a change reached the
/// DbContext — through a repository method or by simply modifying a tracked
/// entity:
/// <list type="bullet">
/// <item>IAuditable: CreatedAt on insert (if not set), UpdatedAt on every insert/update.</item>
/// <item>ISoftDelete: DeletedAt filled when IsDeleted becomes true, cleared on restore.</item>
/// <item>IConcurrencyAware: a new ConcurrencyStamp on every insert/update.</item>
/// <item>IHasDomainEvents: raised events become OutboxMessage rows in the same SaveChanges (same transaction).</item>
/// </list>
/// Register with <c>options.UseIronNet()</c> (see DbContextOptionsBuilderExtensions).
/// </summary>
public sealed class IronNetSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Stamp(DbContext? context)
    {
        if (context is null) return;

        DateTime now = DateTime.UtcNow;

        CaptureDomainEvents(context, now);

        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;

            if (entry.Entity is IAuditable auditable)
            {
                if (entry.State == EntityState.Added && auditable.CreatedAt == default)
                    auditable.CreatedAt = now;

                auditable.UpdatedAt = now;
            }

            if (entry.Entity is ISoftDelete softDelete)
            {
                if (softDelete.IsDeleted && softDelete.DeletedAt is null) softDelete.DeletedAt = now;
                if (!softDelete.IsDeleted && softDelete.DeletedAt is not null) softDelete.DeletedAt = null;
            }

            if (entry.Entity is IConcurrencyAware versioned)
                versioned.ConcurrencyStamp = Guid.NewGuid();
        }
    }

    private static void CaptureDomainEvents(DbContext context, DateTime now)
    {
        // Materialized first: adding outbox rows changes the tracker being enumerated.
        var sources = context.ChangeTracker.Entries<IHasDomainEvents>()
            .Where(e => e.Entity.DomainEvents.Count > 0)
            .Select(e => e.Entity)
            .ToList();

        if (sources.Count == 0) return;

        if (context.Model.FindEntityType(typeof(OutboxMessage)) is null)
            throw new InvalidOperationException(
                "Domain events were raised but the outbox is not mapped. Call modelBuilder.ApplyIronNetOutbox() in OnModelCreating and add a migration.");

        foreach (var source in sources)
        {
            foreach (var domainEvent in source.DomainEvents)
                context.Set<OutboxMessage>().Add(OutboxSerializer.ToMessage(domainEvent, now));

            source.ClearDomainEvents();
        }
    }
}
