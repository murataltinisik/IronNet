using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Maintenance;
using IronNet.Middleware.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace IronNet.Middleware;

/// <summary>
/// Answers 503 (with Retry-After when the end time is known) while
/// maintenance mode is on. Exempt: ExemptPaths, and authenticated users in
/// ExemptRoles. The status is read from ICacheService (shared by all
/// instances) and kept in memory for StatusCacheSeconds.
/// </summary>
public class MaintenanceModeMiddleware
{
    private const string StatusCacheKey = "IronNet:MaintenanceStatus";

    private readonly RequestDelegate _next;
    private readonly MaintenanceModeOptions _options;
    private readonly IMemoryCache _memoryCache;

    public MaintenanceModeMiddleware(RequestDelegate next, IOptions<MaintenanceModeOptions> options, IMemoryCache memoryCache)
    {
        _next = next;
        _options = options.Value;
        _memoryCache = memoryCache;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IMaintenanceModeService maintenanceModeService,
        ICurrentUserService currentUserService,
        ILocalizationService localizationService)
    {
        if (_options.ExemptPaths.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            await _next(context);
            return;
        }

        var status = await _memoryCache.GetOrCreateAsync(StatusCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(Math.Max(0, _options.StatusCacheSeconds));
            try
            {
                return await maintenanceModeService.GetStatusAsync(context.RequestAborted);
            }
            catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
            {
                // Cache unreachable: stay available rather than taking the whole API down.
                return (MaintenanceResponse?)null;
            }
        });

        bool isExempt = currentUserService.IsAuthenticated
                        && currentUserService.Roles.Any(role => _options.ExemptRoles.Contains(role));

        if (status is { IsDown: true } && !isExempt)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "application/json";

            string message = status.Message
                             ?? localizationService.Translate("Exceptions.Request.MaintenanceMode");

            var response = new
            {
                success = false,
                message,
                reason = status.Reason,
                startedAt = status.StartedAt,
                scheduledDownTime = status.ScheduledDownTime,
                isPlanned = status.IsPlanned
            };

            if (status.ScheduledDownTime.HasValue)
            {
                int retryAfterSeconds = (int)Math.Max(0, (status.ScheduledDownTime.Value - DateTime.UtcNow).TotalSeconds);
                context.Response.Headers.RetryAfter = retryAfterSeconds.ToString();
            }

            await context.Response.WriteAsync(JsonSerializer.Serialize(response));
            return;
        }

        await _next(context);
    }
}
