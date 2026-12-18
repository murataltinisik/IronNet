using System.Text;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Webhooks;

/// <summary>Verifies the signature of incoming webhook requests.</summary>
public static class WebhookRequestVerifier
{
    /// <summary>
    /// Reads the raw body (the request stays readable for model binding) and
    /// checks the X-Webhook-Signature header against <paramref name="secrets"/>.
    /// When an ICacheService is registered, a repeated X-Webhook-Id within the
    /// tolerance window is rejected too (replay protection).
    /// </summary>
    public static async Task<bool> VerifyAsync(HttpContext context, IEnumerable<string> secrets)
    {
        var options = context.RequestServices.GetService<IOptions<WebhookOptions>>()?.Value ?? new WebhookOptions();
        var time = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var tolerance = TimeSpan.FromSeconds(options.ToleranceSeconds);

        context.Request.EnableBuffering();
        string body;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
            body = await reader.ReadToEndAsync(context.RequestAborted);
        context.Request.Body.Position = 0;

        if (!WebhookSignature.Verify(body, context.Request.Headers[WebhookSignature.HeaderName], secrets, time.GetUtcNow(), tolerance))
            return false;

        string? deliveryId = context.Request.Headers["X-Webhook-Id"];
        if (deliveryId is { Length: > 0 and <= 100 } && context.RequestServices.GetService<ICacheService>() is { } cache)
            return await cache.SetIfNotExistsAsync($"Webhook:received:{deliveryId}", true, tolerance * 2, context.RequestAborted);

        return true;
    }

    /// <summary>
    /// Minimal APIs: <c>app.MapPost("/hooks/shop", ...).RequireWebhookSignature("Webhooks:Shop:Secret")</c>.
    /// The configuration value may hold several secrets separated by commas (rotation).
    /// Invalid requests get 401 before the handler runs.
    /// </summary>
    public static TBuilder RequireWebhookSignature<TBuilder>(this TBuilder builder, string secretConfigurationKey)
        where TBuilder : IEndpointConventionBuilder
        => builder.AddEndpointFilter(async (context, next) =>
        {
            var secrets = SecretsFrom(context.HttpContext.RequestServices, secretConfigurationKey);
            return await VerifyAsync(context.HttpContext, secrets) ? await next(context) : Results.Unauthorized();
        });

    internal static string[] SecretsFrom(IServiceProvider services, string key)
        => (services.GetRequiredService<IConfiguration>()[key] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// MVC controllers: <c>[VerifyWebhookSignature("Webhooks:Shop:Secret")]</c> on
/// an action or controller answers 401 to requests with a missing, wrong,
/// expired or replayed signature.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class VerifyWebhookSignatureAttribute(string secretConfigurationKey) : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var secrets = WebhookRequestVerifier.SecretsFrom(context.HttpContext.RequestServices, secretConfigurationKey);
        if (!await WebhookRequestVerifier.VerifyAsync(context.HttpContext, secrets))
        {
            context.Result = new UnauthorizedResult();
            return;
        }
        await next();
    }
}
