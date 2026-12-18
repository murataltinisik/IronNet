using System.Diagnostics;

namespace IronNet.Behaviors;

/// <summary>
/// OpenTelemetry-compatible tracing without an OpenTelemetry dependency:
/// PerformanceBehavior opens one Activity per MediatR request on this source.
/// To export them, add the source to your tracer:
/// <c>builder.Services.AddOpenTelemetry().WithTracing(t => t.AddSource(IronNetDiagnostics.SourceName))</c>.
/// When nothing listens, starting an activity costs almost nothing.
/// </summary>
public static class IronNetDiagnostics
{
    public const string SourceName = "IronNet";

    public static readonly ActivitySource ActivitySource = new(SourceName, typeof(IronNetDiagnostics).Assembly.GetName().Version?.ToString());
}
