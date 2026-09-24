namespace IronNet.Middleware.Common;

/// <summary>
/// Configuration for MaintenanceModeMiddleware, specifying which roles
/// (if any) are exempt from maintenance mode — typically administrators
/// who need to remain able to disable it once enabled.
/// </summary>
public class MaintenanceModeOptions
{
    /// <summary>
    /// Roles exempt from maintenance mode. An authenticated user holding
    /// any of these roles bypasses the 503 response entirely. Empty by
    /// default, meaning no one is exempt unless explicitly configured.
    /// </summary>
    public string[] ExemptRoles { get; set; } = [];
}