namespace IronNet.Core.Caching;

/// <summary>
/// Centralizes cache key naming conventions, so the format used to write
/// a key (e.g. during login) and the format used to read it (e.g. in
/// UserVerificationBehavior) can never drift apart. Declared as partial
/// so consuming applications can extend it with their own project-specific
/// key conventions in a separate file, without modifying the framework's
/// own definitions.
/// </summary>
public static partial class CacheKeys
{
    public static string UserStatus(Guid userId) => $"user:{userId}:status";
    
    /// <summary>
    /// The single, application-wide key holding the current
    /// MaintenanceResponse, checked by MaintenanceModeMiddleware on
    /// every request.
    /// </summary>
    public static string MaintenanceStatus => "Maintenance:status";
}