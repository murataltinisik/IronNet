using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Resolves the client's preferred language from the Accept-Language
/// header and sets it as the current request's locale via
/// <see cref="ILocalizationService.SetLocale"/>, so the single-argument
/// <see cref="ILocalizationService.Translate(string, object[])"/>
/// overload (used throughout behaviors, validators, and exception
/// handling) reflects the caller's actual language instead of always
/// falling back to the configured default.
/// </summary>
public class RequestLocalizationMiddleware
{
    private readonly RequestDelegate _next;

    public RequestLocalizationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ILocalizationService localizationService)
    {
        // Read the raw header value directly (e.g. "tr-TR,tr;q=0.9,en;q=0.8")
        // rather than relying on a strongly-typed accessor, since this
        // works without any extra package/using dependency.
        string? acceptLanguage = context.Request.Headers["Accept-Language"].FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(acceptLanguage))
        {
            // Accept-Language can list multiple languages with quality
            // values (e.g. "tr-TR,tr;q=0.9,en;q=0.8"); take just the
            // primary language code from the first, highest-priority entry.
            string languageCode = acceptLanguage.Split(',')[0].Split('-')[0].Trim();
            localizationService.SetLocale(languageCode);
        }

        // If no Accept-Language header is present, ILocalizationService
        // simply falls back to its configured default language —
        // no action needed here in that case.
        await _next(context);
    }
}