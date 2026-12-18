using System.Diagnostics;
using IronNet.Core.Diagnostics;

namespace IronNet.Behaviors;

/// <summary>
/// Kept for existing setups that reference it; the source now lives in
/// <see cref="IronNetTelemetry"/> (Core), together with IronNet's metrics.
/// </summary>
public static class IronNetDiagnostics
{
    public const string SourceName = IronNetTelemetry.Name;
    public static readonly ActivitySource ActivitySource = IronNetTelemetry.ActivitySource;
}
