namespace IronNet.Data.History;

/// <summary>
/// One recorded insert, update or delete of a [TrackChanges] entity. Table
/// "EntityChanges" (ApplyIronNetChangeHistory). Rows are written in the same
/// SaveChanges as the change itself, so a rolled-back change leaves no history.
/// </summary>
public class EntityChange
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>CLR name of the entity, e.g. "Product".</summary>
    public string EntityName { get; set; } = string.Empty;

    /// <summary>Primary key as text (composite keys joined with ",").</summary>
    public string EntityId { get; set; } = string.Empty;

    /// <summary>Created, Updated, Deleted, SoftDeleted or Restored.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>
    /// JSON array of the changed fields:
    /// <c>[{"field":"Price","old":10.5,"new":12}]</c>. [SensitiveData]
    /// fields appear with "***" instead of their values.
    /// </summary>
    public string Changes { get; set; } = "[]";

    /// <summary>The user who made the change; null for system work (jobs, seeding).</summary>
    public string? UserId { get; set; }

    /// <summary>The tenant of the changed row, for multi-tenant applications.</summary>
    public string? TenantId { get; set; }

    public DateTime OccurredAt { get; set; }
}

/// <summary>Values of <see cref="EntityChange.Action"/>.</summary>
public static class EntityChangeActions
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
    public const string SoftDeleted = "SoftDeleted";
    public const string Restored = "Restored";
}
