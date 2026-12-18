using IronNet.Core.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Webhooks;

/// <summary>Thrown for a URL that may not be called (scheme, private address).</summary>
public sealed class WebhookTargetException(string message) : Exception(message);

/// <summary>Thrown when the receiver answered with a non-2xx status; the job retries.</summary>
public sealed class WebhookDeliveryException(HttpStatusCode status, string url)
    : Exception($"Webhook delivery to {url} failed with HTTP {(int)status}.")
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Sends signed webhooks.</summary>
public interface IWebhookSender
{
    /// <summary>
    /// Sends <paramref name="payload"/> as JSON to <paramref name="url"/> now,
    /// signed with <paramref name="secret"/>. Throws on a non-2xx answer.
    /// </summary>
    Task SendAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues the delivery as a background job (retried with backoff). The
    /// secret is stored encrypted with IEncryptionService. Returns the
    /// delivery id, which the receiver sees as X-Webhook-Id and can use to
    /// ignore duplicates.
    /// </summary>
    Task<Guid> QueueAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IWebhookSender"/>
public sealed class WebhookSender(IHttpClientFactory httpClients, IOptions<WebhookOptions> options, IServiceProvider services, TimeProvider time) : IWebhookSender
{
    public const string HttpClientName = "IronNet.Webhooks";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task SendAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default)
        => DeliverAsync(Guid.NewGuid(), url, secret, eventName, JsonSerializer.Serialize(payload, payload.GetType(), Json), cancellationToken);

    public async Task<Guid> QueueAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default)
    {
        ValidateUrl(url, options.Value);

        var queue = services.GetService<IBackgroundJobQueue>()
                    ?? throw new InvalidOperationException("Queued webhooks need background jobs: call services.AddIronNetBackgroundJobs(...).");
        var encryption = services.GetService<IEncryptionService>()
                         ?? throw new InvalidOperationException("Queued webhooks store the secret encrypted: call services.AddIronNetSecurity(...).");

        var job = new DeliverWebhookJob
        {
            DeliveryId = Guid.NewGuid(),
            Url = url,
            EncryptedSecret = encryption.Encrypt(secret),
            Event = eventName,
            Body = JsonSerializer.Serialize(payload, payload.GetType(), Json)
        };

        await queue.EnqueueAsync(job, cancellationToken: cancellationToken);
        return job.DeliveryId;
    }

    /// <summary>
    /// Sends an already serialized body. Signed at send time, so a retry hours
    /// later still carries a fresh timestamp; the delivery id stays the same.
    /// </summary>
    public async Task DeliverAsync(Guid deliveryId, string url, string secret, string eventName, string body, CancellationToken cancellationToken)
    {
        ValidateUrl(url, options.Value);

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
        request.Headers.Add("X-Webhook-Id", deliveryId.ToString());
        request.Headers.Add("X-Webhook-Event", eventName);
        request.Headers.Add(WebhookSignature.HeaderName, WebhookSignature.Create(body, secret, time.GetUtcNow()));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.Value.TimeoutSeconds)));

        using var activity = IronNetTelemetry.ActivitySource.StartActivity($"webhook {eventName}", System.Diagnostics.ActivityKind.Producer);
        activity?.SetTag("webhook.id", deliveryId);
        try
        {
            using var response = await httpClients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) throw new WebhookDeliveryException(response.StatusCode, url);
            IronNetTelemetry.Webhooks.Add(1, new KeyValuePair<string, object?>("outcome", "delivered"));
        }
        catch
        {
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error);
            IronNetTelemetry.Webhooks.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
            throw;
        }
    }

    internal static void ValidateUrl(string url, WebhookOptions options)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && !(options.AllowHttp && uri.Scheme == Uri.UriSchemeHttp)))
            throw new WebhookTargetException($"Webhook URL '{url}' is not an allowed https URL.");

        if (!options.AllowPrivateNetworks && IPAddress.TryParse(uri.Host.Trim('[', ']'), out var literal) && !IpAddressClassifier.IsPublic(literal))
            throw new WebhookTargetException($"Webhook URL '{url}' points to a private address.");
    }

    /// <summary>
    /// The handler of the webhook HttpClient. The address is checked when the
    /// socket connects, after DNS resolution: checking the host name earlier
    /// would let a name that resolves to 127.0.0.1 (or changes between check
    /// and use, "DNS rebinding") through. Redirects are not followed, so a
    /// public URL cannot bounce the request to an internal one.
    /// </summary>
    public static SocketsHttpHandler CreateHandler(WebhookOptions options) => new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (context, cancellationToken) =>
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            IPAddress[] allowed = options.AllowPrivateNetworks ? addresses : addresses.Where(IpAddressClassifier.IsPublic).ToArray();
            if (allowed.Length == 0)
                throw new WebhookTargetException($"Webhook host '{context.DnsEndPoint.Host}' resolves only to private addresses.");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };
}

/// <summary>Background job of a queued webhook delivery.</summary>
public sealed class DeliverWebhookJob : IBackgroundJob
{
    public Guid DeliveryId { get; set; }
    public string Url { get; set; } = string.Empty;
    public string EncryptedSecret { get; set; } = string.Empty;
    public string Event { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
}

public sealed class DeliverWebhookJobHandler(WebhookSender sender, IEncryptionService encryption) : IBackgroundJobHandler<DeliverWebhookJob>
{
    public Task ExecuteAsync(DeliverWebhookJob job, CancellationToken cancellationToken)
        => sender.DeliverAsync(job.DeliveryId, job.Url, encryption.Decrypt(job.EncryptedSecret), job.Event, job.Body, cancellationToken);
}
