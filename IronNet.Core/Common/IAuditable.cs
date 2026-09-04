namespace IronNet.Core.Common;

/// <summary>
/// Defines audit tracking properties for entities that need to record
/// creation and modification metadata.
/// </summary>
public interface IAuditable
{
    /// <summary>
    /// Gets or sets the date and time when the entity was created.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the identifier or username of the user who created the entity.
    /// </summary>
    public string? CreatedBy { get; set; }

    /// <summary>
    /// Gets or sets the date and time when the entity was last updated.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the identifier or username of the user who last updated the entity.
    /// </summary>
    public string? UpdatedBy { get; set; }
}