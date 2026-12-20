<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Middleware

## Registration

- `IApplicationBuilder UseIronNetExceptionHandling(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetSecurityHeaders(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetForceHttps(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetCorrelationId(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetRequestEnrichment(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetRequestLocalization(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetMaintenanceMode(this IApplicationBuilder app)`
- `IApplicationBuilder UseIronNetETags(this IApplicationBuilder app)`: ETags, 304 for unchanged GETs and version stamps for If-Match. Call after UseRouting.
- `IApplicationBuilder UseIronNetHoneypot(this IApplicationBuilder app)`
- `void AddIronNetMiddleware(this IServiceCollection services, IConfiguration configuration)`: Options and services the IronNet middleware need. Sections: "IronNet:Services:ExceptionHandling", "MaintenanceMode", "SecurityHeaders", "ETag" and "Proxy" (trusted reverse proxies).
- `IHealthChecksBuilder AddIronNetHealthChecks(this IServiceCollection services)`: Adds the "database" and "cache" checks (tagged "ready").
- `IEndpointRouteBuilder MapIronNetHealthChecks(this IEndpointRouteBuilder endpoints, string path = "/health")`: Maps two endpoints for load balancers and orchestrators: `{path}/live` (the process answers; no dependency checks) and `{path}/ready` (database and cache reachable), both returning a small JSON body. They are anonymous: put them behind the network boundary if the status itself is sensitive.
