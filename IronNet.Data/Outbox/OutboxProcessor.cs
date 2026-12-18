using IronNet.Core.Diagnostics;
using IronNet.Core.Events;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Outbox;

/// <summary>
/// Publishes pending outbox messages through MediatR. One call to
/// <see cref="ProcessAsync"/> handles one batch: it locks the batch (so other
/// instances skip it), publishes every message, and records success,
/// a retry time (exponential backoff) or a dead letter. The background
/// service calls it in a loop; tests and admin endpoints can call it directly.
/// </summary>
public class OutboxProcessor<TContext> where TContext : DbContext
{
    private const string InMemoryProvider = "Microsoft.EntityFrameworkCore.InMemory";

    private readonly TContext _context;
    private readonly IPublisher _publisher;
    private readonly OutboxOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboxProcessor<TContext>> _logger;
    private readonly IMessageBus? _bus;

    public OutboxProcessor(TContext context, IPublisher publisher, IOptions<OutboxOptions> options, ILogger<OutboxProcessor<TContext>> logger)
        : this(context, publisher, options, logger, TimeProvider.System) { }

    public OutboxProcessor(TContext context, IPublisher publisher, IOptions<OutboxOptions> options, ILogger<OutboxProcessor<TContext>> logger, TimeProvider time)
        : this(context, publisher, options, logger, time, null) { }

    /// <summary>With a bus, integration events go to the broker instead of in-process handlers.</summary>
    public OutboxProcessor(TContext context, IPublisher publisher, IOptions<OutboxOptions> options, ILogger<OutboxProcessor<TContext>> logger, TimeProvider time, IMessageBus? bus)
    {
        _bus = bus;
        _context = context;
        _publisher = publisher;
        _options = options.Value;
        _logger = logger;
        _time = time;
    }

    /// <summary>Publishes one batch and returns how many messages were taken.</summary>
    public async Task<int> ProcessAsync(CancellationToken cancellationToken = default)
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;
        List<OutboxMessage> batch = await ClaimBatchAsync(now, cancellationToken);

        foreach (var message in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                IDomainEvent domainEvent = OutboxSerializer.ToEvent(message);
                if (_bus is not null && domainEvent is IIntegrationEvent)
                    // The outbox id travels as the message id: consumers deduplicate redeliveries with it.
                    await _bus.PublishAsync(new IntegrationMessage(message.Id, IntegrationEventNames.Of(domainEvent.GetType()), message.Content, message.OccurredAt), cancellationToken);
                else
                    await _publisher.Publish(domainEvent, cancellationToken);

                message.ProcessedAt = _time.GetUtcNow().UtcDateTime;
                message.LastError = null;
                IronNetTelemetry.OutboxMessages.Add(1, new KeyValuePair<string, object?>("outcome", "published"));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = Truncate(exception.ToString(), 4000);

                if (message.Attempts >= _options.MaxAttempts)
                {
                    message.DeadLetteredAt = _time.GetUtcNow().UtcDateTime;
                    IronNetTelemetry.OutboxMessages.Add(1, new KeyValuePair<string, object?>("outcome", "dead_lettered"));
                    _logger.LogError(exception, "Outbox message {MessageId} ({Type}) was dead-lettered after {Attempts} attempts", message.Id, message.Type, message.Attempts);
                }
                else
                {
                    message.NextAttemptAt = _time.GetUtcNow().UtcDateTime.Add(Backoff(message.Attempts));
                    IronNetTelemetry.OutboxMessages.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
                    _logger.LogWarning(exception, "Outbox message {MessageId} ({Type}) failed, attempt {Attempts}", message.Id, message.Type, message.Attempts);
                }
            }

            message.LockedUntil = null;
            message.LockId = null;
        }

        if (batch.Count > 0) await _context.SaveChangesAsync(cancellationToken);

        await CleanupAsync(now, cancellationToken);
        return batch.Count;
    }

    /// <summary>
    /// 2^attempts seconds (2 s, 4 s, 8 s …), capped at one hour, so a broken
    /// handler is retried quickly at first and then without hammering.
    /// </summary>
    public static TimeSpan Backoff(int attempts)
        => TimeSpan.FromSeconds(Math.Min(3600, Math.Pow(2, Math.Clamp(attempts, 1, 12))));

    private async Task<List<OutboxMessage>> ClaimBatchAsync(DateTime now, CancellationToken cancellationToken)
    {
        IQueryable<OutboxMessage> due = _context.Set<OutboxMessage>()
            .Where(m => m.ProcessedAt == null
                        && m.DeadLetteredAt == null
                        && m.NextAttemptAt <= now
                        && (m.LockedUntil == null || m.LockedUntil < now))
            .OrderBy(m => m.OccurredAt)
            .Take(Math.Max(1, _options.BatchSize));

        Guid lockId = Guid.NewGuid();
        DateTime lockedUntil = now.AddSeconds(Math.Max(1, _options.LockSeconds));

        if (_context.Database.ProviderName == InMemoryProvider)
        {
            // No set-based UPDATE in the in-memory provider (tests, single process).
            var rows = await due.ToListAsync(cancellationToken);
            rows.ForEach(m => { m.LockId = lockId; m.LockedUntil = lockedUntil; });
            await _context.SaveChangesAsync(cancellationToken);
            return rows;
        }

        // One UPDATE takes the batch atomically: when two instances run it at
        // the same moment, each row ends up with exactly one LockId.
        await due.ExecuteUpdateAsync(setters => setters
            .SetProperty(m => m.LockId, lockId)
            .SetProperty(m => m.LockedUntil, lockedUntil), cancellationToken);

        return await _context.Set<OutboxMessage>()
            .Where(m => m.LockId == lockId)
            .OrderBy(m => m.OccurredAt)
            .ToListAsync(cancellationToken);
    }

    private async Task CleanupAsync(DateTime now, CancellationToken cancellationToken)
    {
        if (_options.RetentionDays <= 0 || _context.Database.ProviderName == InMemoryProvider) return;

        DateTime cutoff = now.AddDays(-_options.RetentionDays);
        await _context.Set<OutboxMessage>()
            .Where(m => m.ProcessedAt != null && m.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
