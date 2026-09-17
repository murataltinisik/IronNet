using Microsoft.AspNetCore.Builder;

namespace IronNet.Middleware;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseIronNetExceptionHandling(this IApplicationBuilder app)
        => app.UseMiddleware<ExceptionHandlingMiddleware>();
    
    public static IApplicationBuilder UseIronNetSecurityHeaders(this IApplicationBuilder app)
        => app.UseMiddleware<SecurityHeadersMiddleware>();
}