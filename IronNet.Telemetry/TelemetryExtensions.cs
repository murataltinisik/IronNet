using System.Diagnostics;
using IronNet.Core.Diagnostics;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace IronNet.Telemetry;

/// <summary>Bound from "IronNet:Telemetry".</summary>
public class TelemetryOptions
{
    /// <summary>service.name in every trace and metric; default the entry assembly name.</summary>
    public string? ServiceName { get; set; }

    public string? ServiceVersion { get; set; }

    /// <summary>deployment.environment, e.g. "production".</summary>
    public string? Environment { get; set; }

    /// <summary>
    /// OTLP endpoint (collector, Jaeger, Grafana, Aspire dashboard…), e.g.
    /// "http://localhost:4317". Empty: the OTEL_EXPORTER_OTLP_ENDPOINT
    /// environment variable, and nothing is exported when that is missing too.
    /// </summary>
    public string? OtlpEndpoint { get; set; }

    /// <summary>"grpc" (4317) or "http" (4318, /v1/traces…).</summary>
    public string OtlpProtocol { get; set; } = "grpc";

    /// <summary>Extra headers for the exporter, e.g. "x-api-key=…" for a hosted backend.</summary>
    public string? OtlpHeaders { get; set; }

    /// <summary>Share of traces kept (0–1). Child spans follow their parent's decision.</summary>
    public double SamplingRatio { get; set; } = 1.0;

    public bool Traces { get; set; } = true;
    public bool Metrics { get; set; } = true;

    /// <summary>Paths not traced (health checks and docs are noise).</summary>
    public List<string> IgnoredPaths { get; set; } = ["/health", "/scalar", "/openapi", "/favicon.ico"];

    /// <summary>
    /// Adds the user id ("enduser.id") and tenant to request spans. Off by
    /// default: user ids are personal data, enable it only when your
    /// telemetry backend may store them.
    /// </summary>
    public bool IncludeUser { get; set; }

    /// <summary>More ActivitySources / Meters to collect (other libraries, your own).</summary>
    public List<string> AdditionalSources { get; set; } = [];
}

public static class TelemetryExtensions
{
    /// <summary>
    /// Sets up OpenTelemetry: traces (ASP.NET Core, HttpClient, IronNet) and
    /// metrics (ASP.NET Core, HttpClient, runtime, IronNet), exported over
    /// OTLP when an endpoint is configured. Settings: "IronNet:Telemetry".
    /// </summary>
    public static IServiceCollection AddIronNetTelemetry(this IServiceCollection services, IConfiguration configuration, Action<TelemetryOptions>? configure = null)
    {
        var options = configuration.GetSection("IronNet:Telemetry").Get<TelemetryOptions>() ?? new TelemetryOptions();
        configure?.Invoke(options);

        string serviceName = options.ServiceName
                             ?? System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name
                             ?? "ironnet-app";
        string? endpoint = options.OtlpEndpoint ?? System.Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        bool export = !string.IsNullOrWhiteSpace(endpoint);
        string[] sources = [IronNetTelemetry.Name, .. options.AdditionalSources];

        var builder = services.AddOpenTelemetry().ConfigureResource(resource =>
        {
            resource.AddService(serviceName, serviceVersion: options.ServiceVersion);
            if (!string.IsNullOrEmpty(options.Environment))
                resource.AddAttributes([new KeyValuePair<string, object>("deployment.environment", options.Environment)]);
        });

        if (options.Traces)
        {
            builder.WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(Math.Clamp(options.SamplingRatio, 0, 1))))
                    .AddSource(sources)
                    .AddAspNetCoreInstrumentation(aspnet =>
                    {
                        aspnet.RecordException = true;
                        aspnet.Filter = context => !options.IgnoredPaths.Any(p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
                        if (options.IncludeUser) aspnet.EnrichWithHttpResponse = EnrichWithUser;
                    })
                    .AddHttpClientInstrumentation(http => http.RecordException = true);

                if (export) tracing.AddOtlpExporter(otlp => Configure(otlp, endpoint!, options, "traces"));
            });
        }

        if (options.Metrics)
        {
            builder.WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(sources)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                if (export) metrics.AddOtlpExporter(otlp => Configure(otlp, endpoint!, options, "metrics"));
            });
        }

        return services;
    }

    private static void EnrichWithUser(Activity activity, HttpResponse response)
    {
        var services = response.HttpContext.RequestServices;
        if (services.GetService<ICurrentUserService>() is { IsAuthenticated: true, UserId: { } userId })
            activity.SetTag("enduser.id", userId);
        if (services.GetService<ITenantContext>()?.TenantId is { } tenant)
            activity.SetTag("tenant.id", tenant);
    }

    private static void Configure(OtlpExporterOptions otlp, string endpoint, TelemetryOptions options, string signal)
    {
        bool http = options.OtlpProtocol.Equals("http", StringComparison.OrdinalIgnoreCase);
        otlp.Protocol = http ? OtlpExportProtocol.HttpProtobuf : OtlpExportProtocol.Grpc;
        // With http/protobuf every signal has its own path; a base address
        // from configuration gets it appended, as the OTLP spec describes.
        otlp.Endpoint = http && !endpoint.Contains("/v1/", StringComparison.Ordinal)
            ? new Uri(endpoint.TrimEnd('/') + "/v1/" + signal)
            : new Uri(endpoint);
        if (!string.IsNullOrEmpty(options.OtlpHeaders)) otlp.Headers = options.OtlpHeaders;
    }
}
