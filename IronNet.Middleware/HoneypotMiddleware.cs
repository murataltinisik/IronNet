using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Detects requests that were routed to a honeypot trap endpoint — any
/// endpoint marked with <see cref="HoneypotTrapAttribute"/> — and
/// reports the hit to <see cref="IHoneypotTrapHandler"/> before the
/// request reaches its controller action. Must run after routing has
/// resolved the endpoint (placed immediately before MapControllers in
/// the pipeline), since it depends on endpoint metadata being populated.
/// </summary>
public class HoneypotMiddleware
{
    private readonly RequestDelegate _next;

    public HoneypotMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    // IHoneypotTrapHandler and IIpService may be Scoped, so they're
    // resolved via the InvokeAsync parameters instead of the constructor.
    public async Task InvokeAsync(HttpContext context, IHoneypotTrapHandler trapHandler, IIpService ipService)
    {
        // Routing must have already run by this point — the endpoint is populated.
        var endpoint = context.GetEndpoint();
        var isTrap = endpoint?.Metadata.GetMetadata<HoneypotTrapAttribute>() is not null;

        if (isTrap)
        {
            // update this to match IIpService's actual method name
            var ipAddress = ipService.GetIpAddress();
            var userAgent = context.Request.Headers.UserAgent.ToString();
            var path = context.Request.Path.Value ?? string.Empty;

            await trapHandler.OnTrapHitAsync(ipAddress, path, userAgent, context.RequestAborted);
        }

        // The request continues regardless of whether the trap was hit —
        // the actual HTTP response (404) is produced by the controller.
        await _next(context);
    }
}