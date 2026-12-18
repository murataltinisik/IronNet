using System.Linq.Expressions;
using IronNet.Core.MultiTenancy;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.MultiTenancy;

/// <summary>
/// Implemented by the application's DbContext so query filters and the save
/// interceptor know the current tenant:
/// <code>
/// public class AppDbContext(DbContextOptions&lt;AppDbContext&gt; options, ITenantContext tenant)
///     : DbContext(options), ITenantDbContext
/// {
///     public string? CurrentTenantId => tenant.TenantId;
///
///     protected override void OnModelCreating(ModelBuilder modelBuilder)
///     {
///         modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
///         modelBuilder.ApplyIronNetMultiTenancy(this).ApplyIronNetConventions();
///     }
/// }
/// </code>
/// </summary>
public interface ITenantDbContext
{
    string? CurrentTenantId { get; }
}

public static class MultiTenancyExtensions
{
    /// <summary>Name of the tenant query filter; ignore it with <see cref="AcrossTenants{T}"/>.</summary>
    public const string TenantFilter = "IronNet.Tenant";

    /// <summary>Name of the soft-delete filter when it is a named filter (tenant entities).</summary>
    public const string SoftDeleteFilter = "IronNet.SoftDelete";

    /// <summary>
    /// Adds the tenant filter to every ITenantEntity: queries only see the
    /// current tenant's rows, and nothing when there is no current tenant.
    /// TenantId becomes required and indexed. Call before ApplyIronNetConventions
    /// (which then adds soft delete as a second, named filter).
    /// </summary>
    public static ModelBuilder ApplyIronNetMultiTenancy<TContext>(this ModelBuilder modelBuilder, TContext context)
        where TContext : DbContext, ITenantDbContext
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned() || entityType.BaseType is not null) continue;
            if (!typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType)) continue;

            if (entityType.GetDeclaredQueryFilters().Any(f => f.IsAnonymous))
                throw new InvalidOperationException(
                    $"{entityType.ClrType.Name} has an unnamed query filter. Tenant entities need named filters " +
                    "(HasQueryFilter(\"Name\", ...)); EF Core cannot combine unnamed and named filters.");

            // "context" as a constant of the context type is what C# emits for
            // "this.CurrentTenantId" inside OnModelCreating: EF swaps it for
            // the DbContext running each query, so the filter uses that
            // context's tenant, not the one the model was built with.
            ParameterExpression entity = Expression.Parameter(entityType.ClrType, "e");
            Expression current = Expression.Property(Expression.Constant(context, typeof(TContext)), nameof(ITenantDbContext.CurrentTenantId));
            var filter = Expression.Lambda(
                Expression.Equal(Expression.Property(entity, nameof(ITenantEntity.TenantId)), current),
                entity);

            var builder = modelBuilder.Entity(entityType.ClrType);
            builder.HasQueryFilter(TenantFilter, filter);
            builder.Property(nameof(ITenantEntity.TenantId)).IsRequired().HasMaxLength(64);
            builder.HasIndex(nameof(ITenantEntity.TenantId));
        }

        return modelBuilder;
    }

    /// <summary>
    /// Lifts the tenant filter for this query (soft delete still applies):
    /// host/admin reports and jobs that work across all tenants.
    /// </summary>
    public static IQueryable<T> AcrossTenants<T>(this IQueryable<T> query) where T : class
        => query.IgnoreQueryFilters([TenantFilter]);

    /// <summary>
    /// Removes the soft-delete filter but keeps every other named filter
    /// (above all the tenant filter); for entities with unnamed filters this
    /// is IgnoreQueryFilters(), as before.
    /// </summary>
    public static IQueryable<T> WithDeleted<T>(this IQueryable<T> query, DbContext context) where T : class
    {
        var filters = context.Model.FindEntityType(typeof(T))?.GetDeclaredQueryFilters();
        if (filters is { Count: > 0 } && filters.All(f => !f.IsAnonymous))
            return filters.Any(f => f.Key == SoftDeleteFilter) ? query.IgnoreQueryFilters([SoftDeleteFilter]) : query;

        return query.IgnoreQueryFilters();
    }
}
