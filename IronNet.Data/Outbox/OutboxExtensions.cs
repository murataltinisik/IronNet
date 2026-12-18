using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.Outbox;

public static class OutboxExtensions
{
    /// <summary>
    /// Maps the "OutboxMessages" table. Call in OnModelCreating, then add a
    /// migration. Without it, saving an entity that raised domain events throws.
    /// </summary>
    public static ModelBuilder ApplyIronNetOutbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.ToTable("OutboxMessages");
            builder.HasKey(m => m.Id);
            builder.Property(m => m.Type).HasMaxLength(500).IsRequired();
            builder.Property(m => m.Content).IsRequired();
            builder.Property(m => m.LastError).HasMaxLength(4000);
            // The processor's query: unprocessed, due, oldest first.
            builder.HasIndex(m => new { m.ProcessedAt, m.NextAttemptAt });
            builder.HasIndex(m => m.LockId);
        });

        return modelBuilder;
    }

    /// <summary>
    /// Registers the outbox processor and the background service that
    /// publishes events. Requires MediatR, <c>UseIronNet()</c> on the
    /// DbContext options and <c>ApplyIronNetOutbox()</c> in the model.
    /// Options: "IronNet:Services:Outbox".
    /// </summary>
    public static IServiceCollection AddIronNetOutbox<TContext>(this IServiceCollection services, IConfiguration? configuration = null)
        where TContext : DbContext
    {
        if (configuration is not null)
            services.AddIronNetOptions<OutboxOptions>(configuration, "IronNet:Services:Outbox");
        else
            services.AddOptions<OutboxOptions>();

        // A factory: the bus and the clock are optional and the container would pick a shorter constructor.
        services.AddScoped(sp => new OutboxProcessor<TContext>(
            sp.GetRequiredService<TContext>(),
            sp.GetRequiredService<MediatR.IPublisher>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<OutboxOptions>>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OutboxProcessor<TContext>>>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            sp.GetService<IronNet.Core.Events.IMessageBus>()));
        services.AddHostedService<OutboxBackgroundService<TContext>>();
        return services;
    }
}
