namespace IronNet.Core.Events;

/// <summary>
/// An event for other services. Raised like a domain event (AddDomainEvent),
/// stored in the outbox with the change that caused it, and sent to the
/// message broker instead of in-process handlers when a bus is registered.
/// </summary>
public interface IIntegrationEvent : IDomainEvent;

/// <summary>The event's name on the broker ("orders.placed"); defaults to the type's name.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class IntegrationEventAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// An integration event on the wire: Id is unique per event (the outbox
/// message id) and consumers deduplicate on it; Name is the routing name;
/// Body is the event's JSON.
/// </summary>
public sealed record IntegrationMessage(Guid Id, string Name, string Body, DateTime OccurredAt);

/// <summary>Sends integration messages to a broker (RabbitMQ, Azure Service Bus). Throw when the broker did not confirm.</summary>
public interface IMessageBus
{
    Task PublishAsync(IntegrationMessage message, CancellationToken cancellationToken = default);
}

public static class IntegrationEventNames
{
    public static string Of(Type type)
        => type.GetCustomAttributes(typeof(IntegrationEventAttribute), inherit: false).Cast<IntegrationEventAttribute>().FirstOrDefault()?.Name ?? type.Name;
}
