using Microsoft.AspNetCore.Builder;

namespace IronNet.Middleware.Extensions;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseIronNetExceptionHandling(this IApplicationBuilder app)
        => app.UseMiddleware<ExceptionHandlingMiddleware>();

    public static IApplicationBuilder UseIronNetSecurityHeaders(this IApplicationBuilder app)
        => app.UseMiddleware<SecurityHeadersMiddleware>();

    public static IApplicationBuilder UseIronNetForceHttps(this IApplicationBuilder app)
        => app.UseMiddleware<ForceHttpsMiddleware>();

    public static IApplicationBuilder UseIronNetCorrelationId(this IApplicationBuilder app)
        => app.UseMiddleware<CorrelationIdMiddleware>();

    public static IApplicationBuilder UseIronNetRequestEnrichment(this IApplicationBuilder app)
        => app.UseMiddleware<RequestEnrichmentMiddleware>();

    public static IApplicationBuilder UseIronNetRequestLocalization(this IApplicationBuilder app)
        => app.UseMiddleware<RequestLocalizationMiddleware>();
    
    public static IApplicationBuilder UseIronNetMaintenanceMode(this IApplicationBuilder app)
        => app.UseMiddleware<MaintenanceModeMiddleware>();
    
    /// <summary>ETags, 304 for unchanged GETs and version stamps for If-Match. Call after UseRouting.</summary>
    public static IApplicationBuilder UseIronNetETags(this IApplicationBuilder app)
        => app.UseMiddleware<ETagMiddleware>();

    public static IApplicationBuilder UseIronNetHoneypot(this IApplicationBuilder app)
        => app.UseMiddleware<HoneypotMiddleware>();
}