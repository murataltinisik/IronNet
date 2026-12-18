using MediatR;

namespace IronNet.Core.Events;

/// <summary>
/// Something that happened in the domain and that other parts of the
/// application react to ("OrderPlaced", "UserRegistered"). Raise it on an
/// entity with <c>entity.AddDomainEvent(...)</c>; IronNet.Data stores it in
/// the outbox in the same transaction as the entity change, and the outbox
/// processor publishes it through MediatR after the commit. Handle it with
/// an <c>INotificationHandler&lt;TEvent&gt;</c>.
/// <para>
/// Events are serialized to JSON: keep them small, immutable records of
/// plain values (ids, amounts), never entities or services. Delivery is
/// at-least-once, so handlers must be idempotent (e.g. check whether the
/// mail for this order was already sent).
/// </para>
/// </summary>
public interface IDomainEvent : INotification;

/// <summary>Implemented by entities that collect domain events until they are saved.</summary>
public interface IHasDomainEvents
{
    /// <summary>Events raised since the entity was loaded or last saved.</summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    /// <summary>Called by IronNet.Data once the events were written to the outbox.</summary>
    void ClearDomainEvents();
}
