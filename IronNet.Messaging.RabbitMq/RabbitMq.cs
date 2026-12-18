using System.Text;
using IronNet.Core.Events;
using IronNet.Core.Options;
using IronNet.Data.Inbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IronNet.Messaging.RabbitMq;

/// <summary>Bound from "IronNet:Services:RabbitMq".</summary>
public class RabbitMqOptions : IValidatedOptions
{
    /// <summary>amqp://user:password@host:5672/vhost (amqps:// for TLS).</summary>
    public string ConnectionString { get; set; } = string.Empty;
    /// <summary>Topic exchange the events are published to; the routing key is the event name.</summary>
    public string Exchange { get; set; } = "ironnet.events";
    /// <summary>This service's queue (consumers only), e.g. "billing".</summary>
    public string? Queue { get; set; }
    public ushort PrefetchCount { get; set; } = 16;
    /// <summary>Handling attempts before a message goes to "{Queue}.dead".</summary>
    public int MaxAttempts { get; set; } = 5;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ConnectionString, "ConnectionString")
        .Required(Exchange, "Exchange")
        .Between(PrefetchCount, 1, 1000, "PrefetchCount")
        .Between(MaxAttempts, 1, 100, "MaxAttempts");
}

/// <summary>One connection per application (RabbitMQ's advice), recovered automatically by the client.</summary>
public sealed class RabbitMqConnection(IOptions<RabbitMqOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true }) return _connection;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true }) return _connection;
            var factory = new ConnectionFactory { Uri = new Uri(options.Value.ConnectionString), AutomaticRecoveryEnabled = true, ClientProvidedName = AppDomain.CurrentDomain.FriendlyName };
            return _connection = await factory.CreateConnectionAsync(cancellationToken);
        }
        finally { _lock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
    }
}

/// <summary>Publishes to the topic exchange and waits for the broker's confirm, so the outbox marks a message sent only when RabbitMQ has it.</summary>
public sealed class RabbitMqMessageBus(RabbitMqConnection connection, IOptions<RabbitMqOptions> options) : IMessageBus, IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(IntegrationMessage message, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var channel = await ChannelAsync(cancellationToken);
            var properties = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.Name,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(new DateTimeOffset(DateTime.SpecifyKind(message.OccurredAt, DateTimeKind.Utc)).ToUnixTimeSeconds())
            };
            // With confirmation tracking this completes when the broker confirms, and throws on a nack.
            await channel.BasicPublishAsync(options.Value.Exchange, message.Name, mandatory: false, properties, Encoding.UTF8.GetBytes(message.Body), cancellationToken);
        }
        catch
        {
            // A failed channel is closed; the next publish opens a new one.
            if (_channel is { IsOpen: false }) _channel = null;
            throw;
        }
        finally { _lock.Release(); }
    }

    private async Task<IChannel> ChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true }) return _channel;
        var conn = await connection.GetAsync(cancellationToken);
        _channel = await conn.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        await _channel.ExchangeDeclareAsync(options.Value.Exchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
        return _channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
    }
}

/// <summary>
/// Consumes this service's queue: bound to the exchange for every registered
/// event, each message handled through the inbox (once), acknowledged after
/// the commit. A failing message is retried with a growing delay and after
/// MaxAttempts moved to "{Queue}.dead".
/// </summary>
public sealed class RabbitMqConsumer<TContext>(
    RabbitMqConnection connection,
    IOptions<RabbitMqOptions> options,
    IntegrationEventRegistry registry,
    IServiceScopeFactory scopes,
    ILogger<RabbitMqConsumer<TContext>> logger) : BackgroundService where TContext : DbContext
{
    private const string AttemptsHeader = "x-ironnet-attempts";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        string queue = o.Queue ?? throw new InvalidOperationException("IronNet:Services:RabbitMq:Queue is required to consume.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var conn = await connection.GetAsync(stoppingToken);
                await using var channel = await conn.CreateChannelAsync(cancellationToken: stoppingToken);
                await DeclareAsync(channel, o, queue, stoppingToken);
                await channel.BasicQosAsync(0, o.PrefetchCount, global: false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, queue, delivery, stoppingToken);
                await channel.BasicConsumeAsync(queue, autoAck: false, consumer, stoppingToken);

                // Runs until the channel closes (broker restart) or the host stops.
                var closed = new TaskCompletionSource();
                channel.ChannelShutdownAsync += (_, _) => { closed.TrySetResult(); return Task.CompletedTask; };
                await closed.Task.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "RabbitMQ consumer for {Queue} stopped; reconnecting", queue);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
    }

    private async Task DeclareAsync(IChannel channel, RabbitMqOptions o, string queue, CancellationToken cancellationToken)
    {
        string dead = $"{queue}.dead";
        await channel.ExchangeDeclareAsync(o.Exchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(dead, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments: new Dictionary<string, object?>
        {
            // Rejected messages go to the dead-letter queue through the default exchange.
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = dead
        }, cancellationToken: cancellationToken);
        foreach (string name in registry.Names)
            await channel.QueueBindAsync(queue, o.Exchange, name, cancellationToken: cancellationToken);
    }

    private async Task HandleAsync(IChannel channel, string queue, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        string name = delivery.BasicProperties.Type ?? delivery.RoutingKey;
        if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var id))
        {
            logger.LogError("Message without a valid id on {Queue}; dead-lettered", queue);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
            return;
        }

        var message = new IntegrationMessage(id, name, Encoding.UTF8.GetString(delivery.Body.Span),
            DateTimeOffset.FromUnixTimeSeconds(delivery.BasicProperties.Timestamp.UnixTime).UtcDateTime);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<InboxProcessor<TContext>>().HandleAsync(message, queue, cancellationToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            int attempts = Attempts(delivery) + 1;
            if (attempts >= options.Value.MaxAttempts)
            {
                logger.LogError(ex, "Message {MessageId} ({Name}) failed {Attempts} times; dead-lettered", id, name, attempts);
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
                return;
            }

            logger.LogWarning(ex, "Message {MessageId} ({Name}) failed, attempt {Attempts}", id, name, attempts);
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempts - 1))), cancellationToken);

            // A copy with the attempt count goes to the back of the queue, then the original is acknowledged.
            var properties = new BasicProperties(delivery.BasicProperties)
            {
                Headers = new Dictionary<string, object?>(delivery.BasicProperties.Headers ?? new Dictionary<string, object?>()) { [AttemptsHeader] = attempts }
            };
            await channel.BasicPublishAsync("", queue, mandatory: false, properties, delivery.Body, cancellationToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
    }

    private static int Attempts(BasicDeliverEventArgs delivery)
        => delivery.BasicProperties.Headers?.TryGetValue(AttemptsHeader, out var value) == true ? Convert.ToInt32(value) : 0;
}

public static class RabbitMqExtensions
{
    /// <summary>Integration events of the outbox go to RabbitMQ (call AddIronNetOutbox too).</summary>
    public static IServiceCollection AddIronNetRabbitMqPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<RabbitMqOptions>(configuration, "IronNet:Services:RabbitMq");
        services.TryAddSingleton<RabbitMqConnection>();
        services.AddSingleton<IMessageBus, RabbitMqMessageBus>();
        return services;
    }

    /// <summary>Consumes the configured queue into the inbox (call AddIronNetInbox&lt;TContext&gt; with the events).</summary>
    public static IServiceCollection AddIronNetRabbitMqConsumer<TContext>(this IServiceCollection services, IConfiguration configuration) where TContext : DbContext
    {
        services.AddIronNetOptions<RabbitMqOptions>(configuration, "IronNet:Services:RabbitMq");
        services.TryAddSingleton<RabbitMqConnection>();
        services.AddHostedService<RabbitMqConsumer<TContext>>();
        return services;
    }
}
