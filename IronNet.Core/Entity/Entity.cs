using IronNet.Core.Common;

namespace IronNet.Core.Entity;

/// <summary>
/// Represents the base class for all domain entities within the framework.
/// Provides a strongly-typed identifier along with built-in audit tracking
/// and soft-delete capabilities, ensuring consistency across derived entities.
/// </summary>
/// <typeparam name="T">
/// The type of the entity's unique identifier. Must be a non-nullable type.
/// </typeparam>
public abstract class Entity<T> : IAuditable, ISoftDelete where T : notnull
{
    /// <summary>
    /// Gets or sets the unique identifier of the entity.
    /// </summary>
    public T Id { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public string? DeletedBy { get; set; }
    public DateTime? DeletedAt { get; set; }
}