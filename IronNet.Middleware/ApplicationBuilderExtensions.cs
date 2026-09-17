using Microsoft.AspNetCore.Builder;

namespace IronNet.Middleware;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseIronNetExceptionHandling(this IApplicationBuilder app)
    {
        return app.UseMiddleware<ExceptionHandlingMiddleware>();
    }
}