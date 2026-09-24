using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Maintenance;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

public class MaintenanceModeMiddleware
{
    private readonly RequestDelegate _next;

    public MaintenanceModeMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IMaintenanceModeService maintenanceModeService,
        ICurrentUserService currentUserService,
        ILocalizationService localizationService)
    {
        var status = await maintenanceModeService.GetStatusAsync(context.RequestAborted);

        // Admins can always bypass maintenance mode — otherwise nobody
        // would be able to disable it once enabled, effectively locking
        // the application (and its administrators) out permanently.
        bool isExemptAdmin = currentUserService.IsAuthenticated && currentUserService.IsInRole("Admin");

        if (status is { IsDown: true } && !isExemptAdmin)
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
                context.Response.Headers["Retry-After"] = retryAfterSeconds.ToString();
            }

            await context.Response.WriteAsync(JsonSerializer.Serialize(response));
            return;
        }

        await _next(context);
    }
}