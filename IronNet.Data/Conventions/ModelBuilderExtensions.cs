using System.Linq.Expressions;
using IronNet.Core.Common;
using IronNet.Data.Interceptors;
using IronNet.Data.MultiTenancy;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Data.Conventions;

public static class ModelBuilderExtensions
{
    /// <summary>
    /// Applies IronNet conventions to every entity in the model. Call it at
    /// the end of OnModelCreating (after ApplyConfigurationsFromAssembly):
    /// <list type="bullet">
    /// <item>ISoftDelete: global query filter <c>!IsDeleted</c>, for entities
    /// that do not already define a filter of their own.</item>
    /// <item>IConcurrencyAware: ConcurrencyStamp becomes a concurrency token.</item>
    /// </list>
    /// </summary>
    public static ModelBuilder ApplyIronNetConventions(this ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            // Owned types and derived types share the root's table/filter.
            if (entityType.IsOwned() || entityType.BaseType is not null) continue;

            Type clrType = entityType.ClrType;

            var filters = entityType.GetDeclaredQueryFilters();
            if (typeof(ISoftDelete).IsAssignableFrom(clrType) && !filters.Any(f => f.IsAnonymous || f.Key == MultiTenancyExtensions.SoftDeleteFilter))
            {
                ParameterExpression parameter = Expression.Parameter(clrType, "e");
                var filter = Expression.Lambda(
                    Expression.Not(Expression.Property(parameter, nameof(ISoftDelete.IsDeleted))),
                    parameter);

                // Next to named filters (the tenant filter) it must be named
                // too, and its name lets "withDeleted" lift only this filter.
                if (filters.Count > 0) modelBuilder.Entity(clrType).HasQueryFilter(MultiTenancyExtensions.SoftDeleteFilter, filter);
                else modelBuilder.Entity(clrType).HasQueryFilter(filter);
            }

            if (typeof(IConcurrencyAware).IsAssignableFrom(clrType))
            {
                modelBuilder.Entity(clrType)
                    .Property(nameof(IConcurrencyAware.ConcurrencyStamp))
                    .IsConcurrencyToken();
            }
        }

        return modelBuilder;
    }
}

public static class DbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Adds the IronNet SaveChanges interceptor (timestamps, soft delete
    /// dates, concurrency stamps). Usage:
    /// <c>services.AddDbContext&lt;AppDbContext&gt;(o => o.UseSqlServer(cs).UseIronNet());</c>
    /// </summary>
    public static DbContextOptionsBuilder UseIronNet(this DbContextOptionsBuilder builder)
        => builder.AddInterceptors(new IronNetSaveChangesInterceptor());

    /// <summary>Generic form, so the call can be chained where a DbContextOptionsBuilder&lt;TContext&gt; is expected.</summary>
    public static DbContextOptionsBuilder<TContext> UseIronNet<TContext>(this DbContextOptionsBuilder<TContext> builder)
        where TContext : DbContext
        => builder.AddInterceptors(new IronNetSaveChangesInterceptor());
}
