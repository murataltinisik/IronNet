using Microsoft.AspNetCore.Builder;

namespace IronNet.Middleware.Extensions;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseIronNetForceHttps(this IApplicationBuilder app)
        => app.UseMiddleware<ForceHttpsMiddleware>();
    
    public static IApplicationBuilder UseIronNetExceptionHandling(this IApplicationBuilder app)
        => app.UseMiddleware<ExceptionHandlingMiddleware>();
    
    public static IApplicationBuilder UseIronNetSecurityHeaders(this IApplicationBuilder app)
        => app.UseMiddleware<SecurityHeadersMiddleware>();
}