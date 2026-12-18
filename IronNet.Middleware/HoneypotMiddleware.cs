using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Middleware;

/// <summary>
/// Reports requests to endpoints marked [HoneypotTrap] (on a controller or an
/// action) to the application's IHoneypotTrapHandler — typically to blacklist
/// the IP. Must run after UseRouting so the endpoint is known. When no
/// handler is registered the middleware does nothing.
/// </summary>
public class HoneypotMiddleware
{
    private readonly RequestDelegate _next;

    public HoneypotMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IIpService ipService)
    {
        var endpoint = context.GetEndpoint();
        bool isTrap = endpoint?.Metadata.GetMetadata<HoneypotTrapAttribute>() is not null;

        if (isTrap
            && ipService.GetIpAddress() is { } ipAddress
            && context.RequestServices.GetService<IHoneypotTrapHandler>() is { } trapHandler)
        {
            var userAgent = context.Request.Headers.UserAgent.ToString();
            var path = context.Request.Path.Value ?? string.Empty;

            await trapHandler.OnTrapHitAsync(ipAddress, path, userAgent, context.RequestAborted);
        }

        await _next(context);
    }
}
