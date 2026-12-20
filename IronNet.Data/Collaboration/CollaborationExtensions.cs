using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Data.Collaboration;

public static class CollaborationExtensions
{
    /// <summary>
    /// Maps "EntityComments", "EntityAttachments" and "ActivityEntries". Call in OnModelCreating before
    /// ApplyIronNetMultiTenancy / ApplyIronNetConventions (they add the tenant and soft-delete filters), then add a migration.
    /// </summary>
    public static ModelBuilder ApplyIronNetCollaboration(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EntityComment>(b =>
        {
            b.ToTable("EntityComments");
            b.HasKey(c => c.Id);
            Target(b);
            b.Property(c => c.AuthorId).HasMaxLength(200).IsRequired();
            b.Property(c => c.Body).IsRequired();
            b.Property(c => c.Mentions).HasMaxLength(4000);
            b.Ignore(c => c.Target);
            b.HasIndex(c => new { c.EntityType, c.EntityId, c.CreatedAt });
            b.HasIndex(c => c.ParentId);
        });
        modelBuilder.Entity<EntityAttachment>(b =>
        {
            b.ToTable("EntityAttachments");
            b.HasKey(a => a.Id);
            Target(b);
            b.Property(a => a.FileName).HasMaxLength(260).IsRequired();
            b.Property(a => a.ContentType).HasMaxLength(200);
            b.Property(a => a.FileLocation).HasMaxLength(1000).IsRequired();
            b.Property(a => a.UploadedBy).HasMaxLength(200).IsRequired();
            b.Ignore(a => a.Target);
            b.HasIndex(a => new { a.EntityType, a.EntityId });
        });
        modelBuilder.Entity<ActivityEntry>(b =>
        {
            b.ToTable("ActivityEntries");
            b.HasKey(a => a.Id);
            Target(b);
            b.Property(a => a.ActorId).HasMaxLength(200);
            b.Property(a => a.Verb).HasMaxLength(100).IsRequired();
            b.Ignore(a => a.Target);
            b.HasIndex(a => new { a.EntityType, a.EntityId, a.At });
            b.HasIndex(a => new { a.ActorId, a.At });
        });
        return modelBuilder;
    }

    private static void Target<T>(EntityTypeBuilder<T> b) where T : class
    {
        b.Property<string>("EntityType").HasMaxLength(100).IsRequired();
        b.Property<string>("EntityId").HasMaxLength(200).IsRequired();
    }

    /// <summary>
    /// Comments, attachments and the activity feed on any entity (options "IronNet:Services:Collaboration"):
    /// <see cref="IComments"/>, <see cref="IAttachments"/> (needs an IStorageService) and <see cref="IActivityFeed"/>.
    /// They add to your DbContext; your SaveChanges (or unit of work) commits them. Requires
    /// <c>ApplyIronNetCollaboration()</c> in the model.
    /// </summary>
    public static IServiceCollection AddIronNetCollaboration<TContext>(this IServiceCollection services, IConfiguration? configuration = null)
        where TContext : DbContext
    {
        if (configuration is not null) services.AddIronNetOptions<CollaborationOptions>(configuration, "IronNet:Services:Collaboration");
        else services.AddOptions<CollaborationOptions>();
        services.TryAddScoped<IActivityFeed, ActivityFeed<TContext>>();
        services.TryAddScoped<IComments, CommentService<TContext>>();
        services.TryAddScoped<IAttachments, AttachmentService<TContext>>();
        return services;
    }
}
