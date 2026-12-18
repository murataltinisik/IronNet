namespace IronNet.Middleware.Common;

/// <summary>Bound from "IronNet:Services:MaintenanceMode".</summary>
public class MaintenanceModeOptions
{
    /// <summary>
    /// Roles that keep using the API during maintenance (e.g. SUPER_ADMIN).
    /// Works only when UseAuthentication runs before UseIronNetMaintenanceMode.
    /// </summary>
    public string[] ExemptRoles { get; set; } = [];

    /// <summary>
    /// Path prefixes that stay available (health checks, the login endpoint
    /// admins need to obtain a token), e.g. ["/health", "/api/auth/login"].
    /// </summary>
    public string[] ExemptPaths { get; set; } = ["/health"];

    /// <summary>
    /// How long each server instance keeps the maintenance status in memory
    /// before asking the cache again. Avoids one Redis round-trip per request;
    /// switching maintenance on/off takes effect within this many seconds.
    /// </summary>
    public int StatusCacheSeconds { get; set; } = 5;
}
