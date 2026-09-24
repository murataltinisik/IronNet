using IronNet.Core.Caching;
using IronNet.Core.Interfaces;
using IronNet.Core.Maintenance;

namespace IronNet.Middleware.Services;

/// <summary>
/// Implements maintenance mode control backed by ICacheService, so the
/// state can be toggled instantly (no deployment/restart needed) and is
/// shared across all instances of the application without requiring a
/// database.
/// </summary>
public class MaintenanceModeService : IMaintenanceModeService
{
    private readonly ICacheService _cacheService;

    public MaintenanceModeService(ICacheService cacheService)
        => _cacheService = cacheService;

    public async Task EnableAsync(MaintenanceResponse status, CancellationToken cancellationToken = default)
    {
        status.IsDown = true;
        status.StartedAt ??= DateTime.UtcNow;

        await _cacheService.SetAsync(CacheKeys.MaintenanceStatus, status, expiration: null, cancellationToken);
    }

    public async Task DisableAsync(CancellationToken cancellationToken = default)
    {
        await _cacheService.RemoveAsync(CacheKeys.MaintenanceStatus, cancellationToken);
    }

    public async Task<MaintenanceResponse?> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        return await _cacheService.GetAsync<MaintenanceResponse>(CacheKeys.MaintenanceStatus, cancellationToken);
    }
}