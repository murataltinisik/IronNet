using System.Reflection;
using System.Text.Json;
using IronNet.Core.Events;
using IronNet.Data.Outbox;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IronNet.Data.Inbox;

/// <summary>A message a consumer has handled; its key makes redeliveries no-ops.</summary>
public class InboxMessage
{
    public Guid MessageId { get; set; }
    public string Consumer { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime ProcessedAt { get; set; }
}

public enum InboxResult { Processed, Duplicate, UnknownEvent }

/// <summary>Integration event names and their types, for the consumers.</summary>
public sealed class IntegrationEventRegistry
{
    private readonly Dictionary<string, Type> _types = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Names => _types.Keys;

    public IntegrationEventRegistry Add<TEvent>() where TEvent : IIntegrationEvent => Add(typeof(TEvent));

    public IntegrationEventRegistry Add(Type type)
    {
        string name = IntegrationEventNames.Of(type);
        if (_types.TryGetValue(name, out var existing) && existing != type)
            throw new InvalidOperationException($"Integration event name '{name}' is used by {existing.FullName} and {type.FullName}.");
        _types[name] = type;
        return this;
    }

    /// <summary>Every concrete IIntegrationEvent of the assembly.</summary>
    public IntegrationEventRegistry AddFromAssembly(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IIntegrationEvent).IsAssignableFrom(t)))
            Add(type);
        return this;
    }

    public Type? Find(string name) => _types.GetValueOrDefault(name);
}

/// <summary>
/// Handles an incoming integration message once: the inbox row and the
/// handlers' changes are saved in one transaction, so a redelivered message
/// (broker retry, publisher retry after a lost confirm) is skipped.
/// The event is published through MediatR (INotificationHandler&lt;TEvent&gt;).
/// </summary>
public sealed class InboxProcessor<TContext>(TContext context, IPublisher publisher, IntegrationEventRegistry registry, TimeProvider? clock = null, ILogger<InboxProcessor<TContext>>? logger = null)
    where TContext : DbContext
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<InboxResult> HandleAsync(IntegrationMessage message, string consumer, CancellationToken cancellationToken = default)
    {
        var type = registry.Find(message.Name);
        if (type is null)
        {
            _logger.LogWarning("Integration message {MessageId} has unknown name {Name}; skipped", message.Id, message.Name);
            return InboxResult.UnknownEvent;
        }

        var inbox = context.Set<InboxMessage>();
        if (await inbox.AnyAsync(m => m.MessageId == message.Id && m.Consumer == consumer, cancellationToken))
            return InboxResult.Duplicate;

        var integrationEvent = (INotification)(JsonSerializer.Deserialize(message.Body, type, OutboxSerializer.Json)
            ?? throw new InvalidOperationException($"Integration message {message.Id} has an empty body."));

        var row = new InboxMessage { MessageId = message.Id, Consumer = consumer, Name = message.Name, ProcessedAt = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime };

        if (!context.Database.IsRelational())
        {
            // No transactions (in-memory provider): the row is saved with the handlers' changes.
            await publisher.Publish(integrationEvent, cancellationToken);
            inbox.Add(row);
            await context.SaveChangesAsync(cancellationToken);
            return InboxResult.Processed;
        }

        bool own = context.Database.CurrentTransaction is null;
        await using var transaction = own ? await context.Database.BeginTransactionAsync(cancellationToken) : null;

        inbox.Add(row);
        try
        {
            // The row first: a concurrent delivery of the same message fails here, before any handler runs.
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.Entry(row).State = EntityState.Detached;
            return InboxResult.Duplicate;
        }

        await publisher.Publish(integrationEvent, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return InboxResult.Processed;
    }

    /// <summary>Deletes inbox rows older than <paramref name="age"/> (longer than any redelivery window).</summary>
    public Task<int> PurgeAsync(TimeSpan age, CancellationToken cancellationToken = default)
    {
        var cutoff = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime - age;
        return context.Set<InboxMessage>().Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }
}

public static class InboxExtensions
{
    /// <summary>Maps "InboxMessages". Add a migration afterwards.</summary>
    public static ModelBuilder ApplyIronNetInbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InboxMessage>(b =>
        {
            b.ToTable("InboxMessages");
            b.HasKey(m => new { m.MessageId, m.Consumer });
            b.Property(m => m.Consumer).HasMaxLength(200);
            b.Property(m => m.Name).HasMaxLength(200).IsRequired();
            b.HasIndex(m => m.ProcessedAt);
        });
        return modelBuilder;
    }

    /// <summary>The inbox and the integration events a service consumes.</summary>
    public static IServiceCollection AddIronNetInbox<TContext>(this IServiceCollection services, Action<IntegrationEventRegistry> events) where TContext : DbContext
    {
        var registry = new IntegrationEventRegistry();
        events(registry);
        services.AddSingleton(registry);
        services.AddScoped(sp => new InboxProcessor<TContext>(
            sp.GetRequiredService<TContext>(), sp.GetRequiredService<IPublisher>(), registry,
            sp.GetService<TimeProvider>(), sp.GetService<ILogger<InboxProcessor<TContext>>>()));
        return services;
    }
}
