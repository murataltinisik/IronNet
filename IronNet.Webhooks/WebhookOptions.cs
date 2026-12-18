namespace IronNet.Webhooks;

/// <summary>Bound from "IronNet:Services:Webhooks".</summary>
public class WebhookOptions
{
    /// <summary>Per-attempt timeout of an outgoing delivery.</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Allow deliveries to private, loopback and link-local addresses. Off by
    /// default: a user who can register a webhook URL could otherwise make the
    /// server call internal services or the cloud metadata endpoint (SSRF).
    /// Turn on only in development.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }

    /// <summary>Only https:// URLs are accepted unless this is true.</summary>
    public bool AllowHttp { get; set; }

    /// <summary>Accepted clock difference when verifying incoming signatures.</summary>
    public int ToleranceSeconds { get; set; } = 300;

    /// <summary>Value of the User-Agent header of deliveries.</summary>
    public string UserAgent { get; set; } = "IronNet-Webhooks/1.0";
}
