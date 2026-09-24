using IronNet.Core.Maintenance;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Provides control over the application's maintenance mode state,
/// checked by MaintenanceModeMiddleware on every request.
/// </summary>
public interface IMaintenanceModeService
{
    /// <summary>
    /// Enables maintenance mode, storing the given status (message,
    /// reason, scheduled end time, etc.) so MaintenanceModeMiddleware can
    /// reject all subsequent requests with 503 and surface these details
    /// to callers. If <see cref="MaintenanceResponse.StartedAt"/> is not
    /// already set, it is populated with the current UTC time.
    /// </summary>
    Task EnableAsync(MaintenanceResponse status, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disables maintenance mode, removing the stored status entirely so
    /// requests are processed normally again. Idempotent — calling this
    /// when maintenance mode is already off has no effect.
    /// </summary>
    Task DisableAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the current maintenance status, if maintenance mode is
    /// enabled. Returns null when maintenance mode is off (no status has
    /// been stored, or it was previously disabled).
    /// </summary>
    Task<MaintenanceResponse?> GetStatusAsync(CancellationToken cancellationToken = default);
}