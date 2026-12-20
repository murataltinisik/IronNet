<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Telemetry

## Registration

- `IServiceCollection AddIronNetTelemetry(this IServiceCollection services, IConfiguration configuration, Action<TelemetryOptions>? configure = null)`: Sets up OpenTelemetry: traces (ASP.NET Core, HttpClient, IronNet) and metrics (ASP.NET Core, HttpClient, runtime, IronNet), exported over OTLP when an endpoint is configured. Settings: "IronNet:Telemetry".
