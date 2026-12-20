<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Http

## Registration

- `IServiceCollection AddIronNetHttpDefaults(this IServiceCollection services, IConfiguration? configuration = null)`: Every HttpClient of the application (IronNet's own included) gets the resilience pipeline and the correlation id: `builder.Services.AddIronNetHttpDefaults(builder.Configuration);`
- `IHttpClientBuilder AddIronNetResilience(this IHttpClientBuilder builder, Action<HttpResilienceOptions>? configure = null)`: The resilience pipeline for one client, from "IronNet:Services:Http" adjusted by `configure`.
