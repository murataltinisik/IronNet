namespace IronNet.Core.Maintenance;

/// <summary>
/// Represents the current maintenance mode state, cached via
/// ICacheService and checked by MaintenanceModeMiddleware on every
/// request. Carrying more than a plain on/off flag lets clients display
/// a meaningful message and, optionally, when normal service is
/// expected to resume.
/// </summary>
public class MaintenanceResponse
{
    /// <summary>Whether the application is currently in maintenance mode.</summary>
    public bool IsDown { get; set; }

    /// <summary>
    /// An optional, user-facing explanation shown while the application
    /// is down (e.g. "Scheduled database upgrade in progress").
    /// </summary>
    public string? Message { get; set; }

    /// <summary>
    /// A short, machine-readable category for this maintenance window
    /// (e.g. "DatabaseMigration", "SecurityPatch"), useful for
    /// logging/filtering without parsing the free-form Message.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>The UTC time maintenance mode was enabled.</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>
    /// The UTC time maintenance is expected to end, if known. Null when
    /// no estimate is available (e.g. an unplanned/emergency maintenance).
    /// </summary>
    public DateTime? ScheduledDownTime { get; set; }

    /// <summary>
    /// Whether this maintenance window was scheduled/announced in
    /// advance, as opposed to an emergency/unplanned outage.
    /// </summary>
    public bool IsPlanned { get; set; }
}