using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IronNet.Middleware.HealthChecks;

/// <summary>Reports the database through IDbConnectionChecker.</summary>
public sealed class DatabaseHealthCheck(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var checker = services.GetService<IDbConnectionChecker>();
        if (checker is null) return HealthCheckResult.Healthy("No IDbConnectionChecker registered.");

        return await checker.CheckAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database is not reachable.");
    }
}

/// <summary>Reports the cache (Redis) through ICacheService.IsConnectedAsync.</summary>
public sealed class CacheHealthCheck(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var cache = services.GetService<ICacheService>();
        if (cache is null) return HealthCheckResult.Healthy("No ICacheService registered.");

        // Degraded, not unhealthy: most endpoints still work without the cache.
        return await cache.IsConnectedAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded("The cache is not reachable.");
    }
}

public static class HealthCheckExtensions
{
    /// <summary>Adds the "database" and "cache" checks (tagged "ready").</summary>
    public static IHealthChecksBuilder AddIronNetHealthChecks(this IServiceCollection services)
        => services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<CacheHealthCheck>("cache", tags: ["ready"]);

    /// <summary>
    /// Maps two endpoints for load balancers and orchestrators:
    /// <c>{path}/live</c> (the process answers; no dependency checks) and
    /// <c>{path}/ready</c> (database and cache reachable), both returning a
    /// small JSON body. They are anonymous: put them behind the network
    /// boundary if the status itself is sensitive.
    /// </summary>
    public static IEndpointRouteBuilder MapIronNetHealthChecks(this IEndpointRouteBuilder endpoints, string path = "/health")
    {
        endpoints.MapHealthChecks($"{path}/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteJson
        });

        endpoints.MapHealthChecks($"{path}/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteJson
        });

        return endpoints;
    }

    private static Task WriteJson(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";

        var body = new
        {
            status = report.Status.ToString(),
            durationMs = (int)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.ToDictionary(e => e.Key, e => new
            {
                status = e.Value.Status.ToString(),
                description = e.Value.Description
            })
        };

        return context.Response.WriteAsync(JsonSerializer.Serialize(body));
    }
}
