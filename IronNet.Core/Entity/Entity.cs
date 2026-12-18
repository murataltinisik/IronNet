using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using IronNet.Core.Common;
using IronNet.Core.Events;

namespace IronNet.Core.Entity;

/// <summary>
/// Represents the base class for all domain entities within the framework.
/// Provides a strongly-typed identifier along with built-in audit tracking
/// and soft-delete capabilities, ensuring consistency across derived entities.
/// </summary>
/// <typeparam name="T">
/// The type of the entity's unique identifier. Must be a non-nullable type.
/// </typeparam>
public abstract class Entity<T> : IAuditable, ISoftDelete, IHasDomainEvents where T : notnull
{
    private List<IDomainEvent>? _domainEvents;

    /// <summary>
    /// Gets or sets the unique identifier of the entity.
    /// </summary>
    public T Id { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; } 
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    /// <summary>
    /// Events raised on this entity that are not saved yet. Not a column and
    /// not part of API responses.
    /// </summary>
    [NotMapped, JsonIgnore]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents ?? (IReadOnlyCollection<IDomainEvent>)[];

    /// <summary>
    /// Records an event that is published after the entity is saved. Public
    /// so command handlers can raise events too, not only the entity itself.
    /// </summary>
    public void AddDomainEvent(IDomainEvent domainEvent)
        => (_domainEvents ??= []).Add(domainEvent);

    /// <inheritdoc />
    public void ClearDomainEvents() => _domainEvents?.Clear();
}
