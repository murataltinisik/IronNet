using Asp.Versioning;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Versioning;

/// <summary>Bound from "IronNet:Services:ApiVersioning".</summary>
public class ApiVersioningSettings : IValidatedOptions
{
    /// <summary>The version of requests that name none, and of controllers without [ApiVersion].</summary>
    public string DefaultVersion { get; set; } = "1.0";
    /// <summary>Header that may carry the version; empty to not read one.</summary>
    public string Header { get; set; } = "X-Api-Version";
    /// <summary>Query parameter that may carry the version; empty to not read one.</summary>
    public string QueryParameter { get; set; } = "api-version";
    /// <summary>Read the version from routes like "api/v{version:apiVersion}/products".</summary>
    public bool UrlSegment { get; set; } = true;
    /// <summary>Answer requests for a version past its sunset date with 410 Gone.</summary>
    public bool RejectAfterSunset { get; set; } = true;
    /// <summary>Retirement plan per version.</summary>
    public List<ApiVersionLifetime> Versions { get; set; } = [];

    public IEnumerable<string> Validate()
    {
        var errors = new OptionErrors()
            .When(!TryParse(DefaultVersion, out _), $"DefaultVersion: \"{DefaultVersion}\" is not an API version (1, 1.0, 2025-01-01).")
            .When(string.IsNullOrWhiteSpace(Header) && string.IsNullOrWhiteSpace(QueryParameter) && !UrlSegment,
                "Header, QueryParameter, UrlSegment: at least one way to send the version is needed.");
        foreach (var v in Versions)
        {
            errors.When(!TryParse(v.Version, out _), $"Versions: \"{v.Version}\" is not an API version.")
                .When(v.DeprecatedAt is null && v.SunsetAt is null, $"Versions[{v.Version}]: DeprecatedAt or SunsetAt is required.")
                .When(v.DeprecatedAt is { } d && v.SunsetAt is { } s && s < d, $"Versions[{v.Version}]: SunsetAt is before DeprecatedAt.")
                .When(v.Link is { Length: > 0 } link && !Uri.TryCreate(link, UriKind.Absolute, out _), $"Versions[{v.Version}]: Link must be an absolute URL.");
        }
        errors.When(Versions.GroupBy(v => v.Version).Any(g => g.Count() > 1), "Versions: a version is listed twice.");
        return errors;
    }

    internal static bool TryParse(string? text, out ApiVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try { version = ApiVersionParser.Default.Parse(text); return true; }
        catch (FormatException) { return false; }
    }
}

/// <summary>When a version stops being recommended and when it stops working.</summary>
public class ApiVersionLifetime
{
    public string Version { get; set; } = "";
    /// <summary>From this moment responses carry a Deprecation header.</summary>
    public DateTimeOffset? DeprecatedAt { get; set; }
    /// <summary>Announced in the Sunset header; after it the version answers 410 (RejectAfterSunset).</summary>
    public DateTimeOffset? SunsetAt { get; set; }
    /// <summary>Migration guide, sent as Link rel="deprecation" / rel="sunset".</summary>
    public string? Link { get; set; }
}

/// <summary>The requested API version is past its sunset date. Answered with 410.</summary>
public class ApiVersionRetiredException(string message) : SafeException(message)
{
    public override int StatusCode => StatusCodes.Status410Gone;
}

public static class ApiVersioningExtensions
{
    /// <summary>
    /// Versioned controllers: <c>[ApiVersion("2.0")]</c> on a controller (or
    /// <c>[MapToApiVersion]</c> on an action) and a route such as
    /// "api/v{version:apiVersion}/products"; the version also comes from the
    /// X-Api-Version header or ?api-version=. Responses report the supported and
    /// deprecated versions; configured versions get Deprecation, Sunset and Link headers.
    /// </summary>
    public static IApiVersioningBuilder AddIronNetApiVersioning(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<ApiVersioningSettings>(configuration, "IronNet:Services:ApiVersioning");
        // Read once here: Asp.Versioning wants its readers and policies at registration time.
        var settings = configuration.GetSection("IronNet:Services:ApiVersioning").Get<ApiVersioningSettings>() ?? new ApiVersioningSettings();
        return services.AddIronNetApiVersioning(settings);
    }

    public static IApiVersioningBuilder AddIronNetApiVersioning(this IServiceCollection services, ApiVersioningSettings settings)
    {
        services.TryAddSingletonOptions(settings);
        var builder = services.AddApiVersioning(o =>
        {
            o.DefaultApiVersion = ApiVersioningSettings.TryParse(settings.DefaultVersion, out var version) ? version : new ApiVersion(1, 0);
            o.AssumeDefaultVersionWhenUnspecified = true;
            o.ReportApiVersions = true;

            var readers = new List<IApiVersionReader>();
            if (settings.UrlSegment) readers.Add(new UrlSegmentApiVersionReader());
            if (!string.IsNullOrWhiteSpace(settings.Header)) readers.Add(new HeaderApiVersionReader(settings.Header));
            if (!string.IsNullOrWhiteSpace(settings.QueryParameter)) readers.Add(new QueryStringApiVersionReader(settings.QueryParameter));
            o.ApiVersionReader = readers.Count == 1 ? readers[0] : ApiVersionReader.Combine(readers);

            foreach (var lifetime in settings.Versions)
            {
                if (!ApiVersioningSettings.TryParse(lifetime.Version, out var v)) continue;
                if (lifetime.DeprecatedAt is { } deprecated)
                {
                    var policy = o.Policies.Deprecate(v).Effective(deprecated);
                    if (lifetime.Link is { Length: > 0 }) policy.Link(lifetime.Link).Type("text/html");
                }
                if (lifetime.SunsetAt is { } sunset)
                {
                    var policy = o.Policies.Sunset(v).Effective(sunset);
                    if (lifetime.Link is { Length: > 0 }) policy.Link(lifetime.Link).Type("text/html");
                }
            }
        });
        builder.AddMvc().AddApiExplorer(o =>
        {
            o.GroupNameFormat = "'v'VVV";
            o.SubstituteApiVersionInUrl = true;
        });
        return builder;
    }

    // The overload without configuration still validates and exposes the settings to the middleware.
    private static void TryAddSingletonOptions(this IServiceCollection services, ApiVersioningSettings settings)
    {
        if (services.Any(d => d.ServiceType == typeof(IConfigureOptions<ApiVersioningSettings>))) return;
        services.AddOptions<ApiVersioningSettings>().Configure(o =>
        {
            o.DefaultVersion = settings.DefaultVersion;
            o.Header = settings.Header;
            o.QueryParameter = settings.QueryParameter;
            o.UrlSegment = settings.UrlSegment;
            o.RejectAfterSunset = settings.RejectAfterSunset;
            o.Versions = settings.Versions;
        });
    }

    /// <summary>410 Gone for versions past their sunset date. Call after UseRouting.</summary>
    public static IApplicationBuilder UseIronNetApiVersioning(this IApplicationBuilder app)
        => app.UseMiddleware<ApiSunsetMiddleware>();
}

/// <summary>Refuses retired versions and logs calls to deprecated ones, so their last users can be found.</summary>
public sealed class ApiSunsetMiddleware(RequestDelegate next, IOptions<ApiVersioningSettings> options, ILogger<ApiSunsetMiddleware> logger, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public Task InvokeAsync(HttpContext context)
    {
        var settings = options.Value;
        if (settings.Versions.Count == 0) return next(context);

        ApiVersion? requested;
        try { requested = context.RequestedApiVersion; }
        catch (AmbiguousApiVersionException) { return next(context); }
        // A request without a version uses the default one.
        if (requested is null && ApiVersioningSettings.TryParse(settings.DefaultVersion, out var fallback)) requested = fallback;
        if (requested is null) return next(context);

        var now = _clock.GetUtcNow();
        foreach (var lifetime in settings.Versions)
        {
            if (!ApiVersioningSettings.TryParse(lifetime.Version, out var version) || version != requested) continue;
            if (settings.RejectAfterSunset && lifetime.SunsetAt <= now)
            {
                var localization = context.RequestServices.GetRequiredService<ILocalizationService>();
                throw new ApiVersionRetiredException(localization.Translate("Exceptions.Api.VersionRetired", (object)requested.ToString()));
            }
            if (lifetime.DeprecatedAt <= now)
                logger.LogInformation("Deprecated API version {Version} called: {Method} {Path}", requested, context.Request.Method, context.Request.Path);
            break;
        }
        return next(context);
    }
}
