using System.Text.Json;
using IronNet.Core.Events;

namespace IronNet.Data.Outbox;

/// <summary>Converts domain events to and from outbox rows.</summary>
public static class OutboxSerializer
{
    /// <summary>The JSON settings of stored events (and of integration message bodies).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static OutboxMessage ToMessage(IDomainEvent domainEvent, DateTime now)
    {
        Type type = domainEvent.GetType();

        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            // Assembly name without version: a redeploy with a new assembly
            // version must still read the rows written before it.
            Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Content = JsonSerializer.Serialize(domainEvent, type, Json),
            OccurredAt = now,
            NextAttemptAt = now
        };
    }

    /// <summary>
    /// Restores the event. Only types that implement IDomainEvent are
    /// created, so a tampered Type column cannot instantiate arbitrary classes.
    /// </summary>
    public static IDomainEvent ToEvent(OutboxMessage message)
    {
        Type type = System.Type.GetType(message.Type, throwOnError: false)
                    ?? throw new InvalidOperationException($"Outbox event type '{message.Type}' could not be loaded.");

        if (!typeof(IDomainEvent).IsAssignableFrom(type))
            throw new InvalidOperationException($"Outbox type '{message.Type}' is not an IDomainEvent.");

        return (IDomainEvent)(JsonSerializer.Deserialize(message.Content, type, Json)
                              ?? throw new InvalidOperationException($"Outbox message {message.Id} has empty content."));
    }
}
