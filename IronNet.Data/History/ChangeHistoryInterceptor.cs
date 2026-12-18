using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Attributes;
using IronNet.Core.Common;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.History;

/// <summary>
/// Writes an <see cref="EntityChange"/> row for every change of a
/// [TrackChanges] entity. Register per scope so it sees the current user:
/// <c>services.AddDbContext&lt;AppDbContext&gt;((sp, o) => o.UseSqlServer(cs).UseIronNet().UseIronNetChangeHistory(sp));</c>
/// (not with DbContext pooling: a pooled context would keep the first user).
/// </summary>
public sealed class ChangeHistoryInterceptor(IServiceProvider? services) : SaveChangesInterceptor
{
    private const string Masked = "***";

    /// <summary>Rows whose entity got its key from the database: filled in after the save.</summary>
    private readonly ConditionalWeakTable<DbContext, List<(EntityChange Change, EntityEntry Entry)>> _pending = new();

    private static readonly HashSet<string> Noise = [nameof(IAuditable.UpdatedAt), nameof(IConcurrencyAware.ConcurrencyStamp)];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Record(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (FixKeys(eventData.Context)) eventData.Context!.SaveChanges();
        return base.SavedChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (FixKeys(eventData.Context)) await eventData.Context!.SaveChangesAsync(cancellationToken);
        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is not null) _pending.Remove(eventData.Context);
        base.SaveChangesFailed(eventData);
    }

    private void Record(DbContext? context)
    {
        if (context is null || context.Model.FindEntityType(typeof(EntityChange)) is null) return;

        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                        && e.Entity is not EntityChange
                        && e.Metadata.ClrType.IsDefined(typeof(TrackChangesAttribute), inherit: true))
            .ToList();
        if (entries.Count == 0) return;

        string? userId = services?.GetService<ICurrentUserService>()?.UserId;
        DateTime now = DateTime.UtcNow;

        foreach (var entry in entries)
        {
            var (action, fields) = Describe(entry);
            if (fields.Count == 0 && action == EntityChangeActions.Updated) continue;

            var change = new EntityChange
            {
                EntityName = entry.Metadata.ClrType.Name,
                EntityId = KeyOf(entry),
                Action = action,
                Changes = fields.ToJsonString(),
                UserId = userId,
                TenantId = (entry.Entity as ITenantEntity)?.TenantId,
                OccurredAt = now
            };
            context.Set<EntityChange>().Add(change);

            if (entry.Properties.Any(p => p.Metadata.IsPrimaryKey() && p.IsTemporary))
                _pending.GetOrCreateValue(context).Add((change, entry));
        }
    }

    private static (string Action, JsonArray Fields) Describe(EntityEntry entry)
    {
        var fields = new JsonArray();
        string action = entry.State switch
        {
            EntityState.Added => EntityChangeActions.Created,
            EntityState.Deleted => EntityChangeActions.Deleted,
            _ => EntityChangeActions.Updated
        };

        foreach (var property in entry.Properties)
        {
            var info = property.Metadata.PropertyInfo;
            if (info is null || info.IsDefined(typeof(IgnoreChangesAttribute)) || Noise.Contains(info.Name)) continue;
            // Personal data is masked too: an erasure must not leave the values in the history.
            bool sensitive = info.IsDefined(typeof(SensitiveDataAttribute)) || info.IsDefined(typeof(PersonalDataAttribute));

            switch (entry.State)
            {
                case EntityState.Added when property.CurrentValue is not null:
                    fields.Add(Field(info.Name, null, property.CurrentValue, sensitive, includeOld: false));
                    break;
                case EntityState.Deleted:
                    fields.Add(Field(info.Name, property.OriginalValue, null, sensitive, includeNew: false));
                    break;
                case EntityState.Modified when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                    fields.Add(Field(info.Name, property.OriginalValue, property.CurrentValue, sensitive));
                    if (info.Name == nameof(ISoftDelete.IsDeleted))
                        action = property.CurrentValue is true ? EntityChangeActions.SoftDeleted : EntityChangeActions.Restored;
                    break;
            }
        }

        return (action, fields);
    }

    private static JsonObject Field(string name, object? old, object? @new, bool sensitive, bool includeOld = true, bool includeNew = true)
    {
        var field = new JsonObject { ["field"] = name };
        if (includeOld) field["old"] = sensitive ? Masked : JsonSerializer.SerializeToNode(old);
        if (includeNew) field["new"] = sensitive ? Masked : JsonSerializer.SerializeToNode(@new);
        return field;
    }

    private static string KeyOf(EntityEntry entry)
        => string.Join(",", entry.Metadata.FindPrimaryKey()?.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString()) ?? []);

    /// <summary>Copies the database-generated keys into their history rows; true when a second save is needed.</summary>
    private bool FixKeys(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending)) return false;
        _pending.Remove(context);

        foreach (var (change, entry) in pending) change.EntityId = KeyOf(entry);
        return pending.Count > 0;
    }
}

public static class ChangeHistoryExtensions
{
    /// <summary>
    /// Records changes of [TrackChanges] entities. Pass the scope's service
    /// provider (AddDbContext((sp, o) => ...)) so the current user is known.
    /// </summary>
    public static DbContextOptionsBuilder UseIronNetChangeHistory(this DbContextOptionsBuilder builder, IServiceProvider? services = null)
        => builder.AddInterceptors(new ChangeHistoryInterceptor(services));

    /// <summary>Generic form, so the call can be chained where a DbContextOptionsBuilder&lt;TContext&gt; is expected.</summary>
    public static DbContextOptionsBuilder<TContext> UseIronNetChangeHistory<TContext>(this DbContextOptionsBuilder<TContext> builder, IServiceProvider? services = null)
        where TContext : DbContext
        => builder.AddInterceptors(new ChangeHistoryInterceptor(services));

    /// <summary>Maps the EntityChanges table; add a migration afterwards.</summary>
    public static ModelBuilder ApplyIronNetChangeHistory(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EntityChange>(b =>
        {
            b.ToTable("EntityChanges");
            b.HasKey(x => x.Id);
            b.Property(x => x.EntityName).HasMaxLength(200).IsRequired();
            b.Property(x => x.EntityId).HasMaxLength(200).IsRequired();
            b.Property(x => x.Action).HasMaxLength(20).IsRequired();
            b.Property(x => x.UserId).HasMaxLength(100);
            b.Property(x => x.TenantId).HasMaxLength(64);
            b.HasIndex(x => new { x.EntityName, x.EntityId, x.OccurredAt });
            b.HasIndex(x => x.UserId);
        });
        return modelBuilder;
    }

    /// <summary>The history of one entity, newest first.</summary>
    public static IQueryable<EntityChange> HistoryOf<TEntity>(this DbContext context, object id)
        => context.Set<EntityChange>().AsNoTracking()
            .Where(c => c.EntityName == typeof(TEntity).Name && c.EntityId == id.ToString())
            .OrderByDescending(c => c.OccurredAt);
}
