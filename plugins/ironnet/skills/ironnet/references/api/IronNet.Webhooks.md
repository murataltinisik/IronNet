<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Webhooks

## Registration

- `IServiceCollection AddIronNetWebhooks(this IServiceCollection services, IConfiguration? configuration = null)`: Adds `IWebhookSender` with an SSRF-safe HttpClient and the handler of queued deliveries. Options: "IronNet:Services:Webhooks".

## `IWebhookSender`

Sends signed webhooks.

- `Task SendAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default)`: Sends `payload` as JSON to `url` now, signed with `secret`. Throws on a non-2xx answer.
- `Task<Guid> QueueAsync(string url, string secret, string eventName, object payload, CancellationToken cancellationToken = default)`: Queues the delivery as a background job (retried with backoff). The secret is stored encrypted with IEncryptionService. Returns the delivery id, which the receiver sees as X-Webhook-Id and can use to ignore duplicates.
