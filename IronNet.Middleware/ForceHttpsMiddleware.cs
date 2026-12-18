using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Web.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Middleware;

/// <summary>
/// Refuses plain-HTTP requests with 400 (an API should not silently redirect
/// a POST and its credentials). Behind a reverse proxy that terminates TLS,
/// X-Forwarded-Proto is honoured when the proxy is trusted
/// (ForwardedHeadersTrust), so the API does not reject every request there.
/// </summary>
public class ForceHttpsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ForwardedHeadersTrust _trust;

    public ForceHttpsMiddleware(RequestDelegate next, IOptions<ForwardedHeadersTrust> trust)
    {
        _next = next;
        _trust = trust.Value;
    }

    public async Task InvokeAsync(HttpContext context, ILocalizationService localizationService)
    {
        if (!IsHttps(context))
        {
            context.Response.ContentType = "application/json";
            context.Response.StatusCode = StatusCodes.Status400BadRequest;

            var response = new
            {
                Success = false,
                Status = StatusCodes.Status400BadRequest,
                Message = localizationService.Translate("Exceptions.Request.HttpsRequired")
            };

            await context.Response.WriteAsync(JsonSerializer.Serialize(response));
            return;
        }

        await _next(context);
    }

    internal bool IsHttps(HttpContext context)
    {
        if (context.Request.IsHttps) return true;

        string proto = context.Request.Headers["X-Forwarded-Proto"].ToString();
        // With several proxies the header is "https,http": the first hop is the client's.
        string first = proto.Split(',')[0].Trim();

        return first.Equals("https", StringComparison.OrdinalIgnoreCase)
               && _trust.IsTrusted(context.Connection.RemoteIpAddress);
    }
}
