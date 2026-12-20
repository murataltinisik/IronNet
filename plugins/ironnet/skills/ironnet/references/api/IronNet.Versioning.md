<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Versioning

## Registration

- `IApiVersioningBuilder AddIronNetApiVersioning(this IServiceCollection services, IConfiguration configuration)`: Versioned controllers: `[ApiVersion("2.0")]` on a controller (or `[MapToApiVersion]` on an action) and a route such as "api/v{version:apiVersion}/products"; the version also comes from the X-Api-Version header or ?api-version=. Responses report the supported and deprecated versions; configured versions get Deprecation, Sunset and Link headers.
- `IApiVersioningBuilder AddIronNetApiVersioning(this IServiceCollection services, ApiVersioningSettings settings)`
- `IApplicationBuilder UseIronNetApiVersioning(this IApplicationBuilder app)`: 410 Gone for versions past their sunset date. Call after UseRouting.
