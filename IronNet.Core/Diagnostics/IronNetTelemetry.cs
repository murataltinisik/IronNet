using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace IronNet.Core.Diagnostics;

/// <summary>
/// The traces and metrics IronNet emits, with no OpenTelemetry dependency:
/// System.Diagnostics types only. IronNet.Telemetry (AddIronNetTelemetry)
/// subscribes to both; any other OpenTelemetry setup can do the same with
/// <c>AddSource(IronNetTelemetry.Name)</c> and <c>AddMeter(IronNetTelemetry.Name)</c>.
/// Recording costs almost nothing while nothing listens.
/// </summary>
public static class IronNetTelemetry
{
    public const string Name = "IronNet";

    private static readonly string? Version = typeof(IronNetTelemetry).Assembly.GetName().Version?.ToString();

    public static readonly ActivitySource ActivitySource = new(Name, Version);

    public static readonly Meter Meter = new(Name, Version);

    /// <summary>MediatR requests by request name and outcome (ok / error).</summary>
    public static readonly Histogram<double> RequestDuration = Meter.CreateHistogram<double>(
        "ironnet.request.duration", "s", "Duration of MediatR requests.");

    /// <summary>Outbox messages published (outcome: published / failed / dead_lettered).</summary>
    public static readonly Counter<long> OutboxMessages = Meter.CreateCounter<long>(
        "ironnet.outbox.messages", "{message}", "Outbox messages handled.");

    /// <summary>Background jobs run (job type and outcome: succeeded / failed / dead_lettered).</summary>
    public static readonly Counter<long> Jobs = Meter.CreateCounter<long>(
        "ironnet.jobs.runs", "{job}", "Background job runs.");

    public static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>(
        "ironnet.jobs.duration", "s", "Duration of background job runs.");

    /// <summary>Outgoing webhook deliveries (outcome: delivered / failed).</summary>
    public static readonly Counter<long> Webhooks = Meter.CreateCounter<long>(
        "ironnet.webhooks.deliveries", "{delivery}", "Outgoing webhook deliveries.");

    /// <summary>Requests refused by a security behavior (reason: rate_limit, brute_force, forbidden…).</summary>
    public static readonly Counter<long> Refusals = Meter.CreateCounter<long>(
        "ironnet.security.refusals", "{request}", "Requests refused by security checks.");

    /// <summary>Feature flag evaluations (feature and result: on / off).</summary>
    public static readonly Counter<long> FeatureEvaluations = Meter.CreateCounter<long>(
        "ironnet.features.evaluations", "{evaluation}", "Feature flag evaluations.");
}
