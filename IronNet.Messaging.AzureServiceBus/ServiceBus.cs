using Azure.Messaging.ServiceBus;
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

namespace IronNet.Messaging.AzureServiceBus;

/// <summary>Bound from "IronNet:Services:ServiceBus".</summary>
public class ServiceBusOptions : IValidatedOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public string Topic { get; set; } = "ironnet-events";
    /// <summary>This service's subscription (consumers only). Filter it on the message Subject (the event name).</summary>
    public string? Subscription { get; set; }
    public int MaxConcurrentCalls { get; set; } = 8;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ConnectionString, "ConnectionString")
        .Required(Topic, "Topic")
        .Between(MaxConcurrentCalls, 1, 256, "MaxConcurrentCalls");
}

public static class ServiceBusMessages
{
    /// <summary>MessageId = event id (enables the topic's duplicate detection), Subject = event name.</summary>
    public static ServiceBusMessage ToServiceBus(IntegrationMessage message) => new(BinaryData.FromString(message.Body))
    {
        MessageId = message.Id.ToString(),
        Subject = message.Name,
        ContentType = "application/json",
        ApplicationProperties = { ["occurredAt"] = DateTime.SpecifyKind(message.OccurredAt, DateTimeKind.Utc) }
    };

    public static IntegrationMessage FromServiceBus(ServiceBusReceivedMessage message) => new(
        Guid.TryParse(message.MessageId, out var id) ? id : throw new InvalidOperationException($"Message id '{message.MessageId}' is not a GUID."),
        message.Subject,
        message.Body.ToString(),
        message.ApplicationProperties.TryGetValue("occurredAt", out var at) && at is DateTime time ? time : message.EnqueuedTime.UtcDateTime);
}

public sealed class ServiceBusMessageBus(ServiceBusClient client, IOptions<ServiceBusOptions> options) : IMessageBus, IAsyncDisposable
{
    private readonly ServiceBusSender _sender = client.CreateSender(options.Value.Topic);

    public Task PublishAsync(IntegrationMessage message, CancellationToken cancellationToken = default)
        => _sender.SendMessageAsync(ServiceBusMessages.ToServiceBus(message), cancellationToken);

    public ValueTask DisposeAsync() => _sender.DisposeAsync();
}

/// <summary>
/// Processes the subscription: each message through the inbox (once), completed
/// after the commit, abandoned on failure so Service Bus redelivers it and
/// dead-letters it after the subscription's MaxDeliveryCount.
/// </summary>
public sealed class ServiceBusConsumer<TContext>(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    IServiceScopeFactory scopes,
    ILogger<ServiceBusConsumer<TContext>> logger) : IHostedService, IAsyncDisposable where TContext : DbContext
{
    private ServiceBusProcessor? _processor;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        string subscription = o.Subscription ?? throw new InvalidOperationException("IronNet:Services:ServiceBus:Subscription is required to consume.");

        _processor = client.CreateProcessor(o.Topic, subscription, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = o.MaxConcurrentCalls
        });
        _processor.ProcessMessageAsync += async args =>
        {
            var message = ServiceBusMessages.FromServiceBus(args.Message);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<InboxProcessor<TContext>>().HandleAsync(message, subscription, args.CancellationToken);
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        };
        // An exception in the handler abandons the message (AutoComplete off); this only logs.
        _processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Service Bus {Source} failed for {Entity}", args.ErrorSource, args.EntityPath);
            return Task.CompletedTask;
        };
        await _processor.StartProcessingAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_processor is not null) await _processor.StopProcessingAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_processor is not null) await _processor.DisposeAsync();
    }
}

public static class ServiceBusExtensions
{
    public static IServiceCollection AddIronNetServiceBusPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        AddClient(services, configuration);
        services.AddSingleton<IMessageBus, ServiceBusMessageBus>();
        return services;
    }

    public static IServiceCollection AddIronNetServiceBusConsumer<TContext>(this IServiceCollection services, IConfiguration configuration) where TContext : DbContext
    {
        AddClient(services, configuration);
        services.AddHostedService<ServiceBusConsumer<TContext>>();
        return services;
    }

    private static void AddClient(IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<ServiceBusOptions>(configuration, "IronNet:Services:ServiceBus");
        services.TryAddSingleton(sp => new ServiceBusClient(sp.GetRequiredService<IOptions<ServiceBusOptions>>().Value.ConnectionString));
    }
}
