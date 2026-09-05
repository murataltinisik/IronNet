namespace IronNet.Core.Common;

public interface ISoftDelete
{
    /// <summary>
    /// Gets or sets a value indicating whether the entity has been soft-deleted.
    /// When set to <c>true</c>, the entity is treated as deleted without being
    /// physically removed from the data store.
    /// </summary>
    public bool IsDeleted { get; set; }

    /// <summary>
    /// Gets or sets the date and time when the entity was deleted.
    /// </summary>
    public DateTime? DeletedAt { get; set; }
}