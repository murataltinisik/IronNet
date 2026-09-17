using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Rejects any HTTP (non-HTTPS) request outright, rather than redirecting
/// it. Useful as a stricter alternative to ASP.NET Core's built-in
/// UseHttpsRedirection, which redirects (potentially leaking data over
/// the initial insecure request) instead of refusing the request entirely.
/// </summary>
public class ForceHttpsMiddleware
{
    private readonly RequestDelegate _next;

    public ForceHttpsMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.IsHttps)
        {
            context.Response.ContentType = "application/json";
            context.Response.StatusCode = StatusCodes.Status400BadRequest;

            var response = new
            {
                success = false,
                message = "HTTPS is required."
            };

            await context.Response.WriteAsync(JsonSerializer.Serialize(response));
            return;
        }

        await _next(context);
    }
}