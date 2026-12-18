using Azure.Messaging.ServiceBus;
using IronNet.Core.Events;
using IronNet.Data.Conventions;
using IronNet.Data.Inbox;
using IronNet.Data.Outbox;
using IronNet.Messaging.AzureServiceBus;
using IronNet.Messaging.RabbitMq;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace IronNet.Tests.Integration;

[IntegrationEvent("orders.placed")]
public sealed record OrderPlaced(Guid OrderId, decimal Total) : IIntegrationEvent;

public sealed record StockLow(string Sku) : IIntegrationEvent;

public class Invoice
{
    public int Id { get; set; }
    public Guid OrderId { get; set; }
}

public class BillingContext(DbContextOptions<BillingContext> options) : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetInbox().ApplyIronNetOutbox();
}

public sealed class Failures
{
    public int Remaining;
    public int Calls;
}

public sealed class CreateInvoice(BillingContext db, Failures failures) : INotificationHandler<OrderPlaced>
{
    public Task Handle(OrderPlaced notification, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref failures.Calls);
        db.Invoices.Add(new Invoice { OrderId = notification.OrderId });
        if (Interlocked.Decrement(ref failures.Remaining) >= 0) throw new InvalidOperationException("billing down");
        return Task.CompletedTask;
    }
}

public sealed class RecordingBus : IMessageBus
{
    public readonly List<IntegrationMessage> Sent = [];
    public Task PublishAsync(IntegrationMessage message, CancellationToken cancellationToken = default)
    {
        lock (Sent) Sent.Add(message);
        return Task.CompletedTask;
    }
}


public class IntegrationEventTests : IAsyncLifetime
{
    // A file, not a shared in-memory connection: each context opens its own connection,
    // so concurrent deliveries meet SQLite's real writer locking.
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"inbox-{Guid.NewGuid():N}.db");
    private string _db => $"Data Source={_file};Pooling=False;Default Timeout=30";
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        _services = Build(_db, configure: null);
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BillingContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        File.Delete(_file);
    }

    private static ServiceProvider Build(string db, Action<IServiceCollection>? configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Failures>();
        services.AddDbContext<BillingContext>(o => o.UseSqlite(db));
        services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<CreateInvoice>());
        services.AddIronNetInbox<BillingContext>(events => events.Add<OrderPlaced>());
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private async Task<InboxResult> Deliver(IntegrationMessage message, string consumer = "billing")
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InboxProcessor<BillingContext>>().HandleAsync(message, consumer);
    }

    private async Task<int> Invoices()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BillingContext>().Invoices.CountAsync();
    }

    private static IntegrationMessage Message(Guid? id = null) => new(id ?? Guid.NewGuid(), "orders.placed", """{"orderId":"0f8fad5b-d9cb-469f-a165-70867728950e","total":12.5}""", DateTime.UtcNow);

    [Fact]
    public async Task The_inbox_handles_each_message_once_per_consumer()
    {
        var message = Message();
        Assert.Equal(InboxResult.Processed, await Deliver(message));
        Assert.Equal(InboxResult.Duplicate, await Deliver(message));
        Assert.Equal(InboxResult.Processed, await Deliver(message, consumer: "analytics"));
        Assert.Equal(InboxResult.UnknownEvent, await Deliver(message with { Name = "nobody.listens" }));
        Assert.Equal(2, await Invoices());
    }

    [Fact]
    public async Task A_failing_handler_leaves_nothing_behind_and_the_retry_succeeds()
    {
        _services.GetRequiredService<Failures>().Remaining = 1;
        var message = Message();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Deliver(message));
        Assert.Equal(0, await Invoices());

        Assert.Equal(InboxResult.Processed, await Deliver(message));
        Assert.Equal(1, await Invoices());
    }

    [Fact]
    public async Task Concurrent_redeliveries_run_the_handler_once()
    {
        var message = Message();
        // SQLite serializes writers; the losers see the inbox row or fail on its key.
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            try { return await Deliver(message); }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException) { return InboxResult.Duplicate; }
        })));
        Assert.Single(results, r => r == InboxResult.Processed);
        Assert.Equal(1, await Invoices());
    }

    [Fact]
    public async Task The_outbox_sends_integration_events_to_the_bus_with_their_id()
    {
        var bus = new RecordingBus();
        var published = new List<object>();
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BillingContext>();

        var placed = OutboxSerializer.ToMessage(new OrderPlaced(Guid.NewGuid(), 99), DateTime.UtcNow);
        var local = OutboxSerializer.ToMessage(new ProductRenamed(Guid.NewGuid(), "x"), DateTime.UtcNow);
        context.AddRange(placed, local);
        await context.SaveChangesAsync();

        var processor = new OutboxProcessor<BillingContext>(context, new Publisher(published), Options.Create(new OutboxOptions()),
            NullLogger<OutboxProcessor<BillingContext>>.Instance, TimeProvider.System, bus);
        Assert.Equal(2, await processor.ProcessAsync());

        var sent = Assert.Single(bus.Sent);
        Assert.Equal((placed.Id, "orders.placed"), (sent.Id, sent.Name));
        Assert.IsType<ProductRenamed>(Assert.Single(published));
        Assert.Equal("StockLow", IntegrationEventNames.Of(typeof(StockLow)));
    }

    private sealed class Publisher(List<object> published) : IPublisher
    {
        public Task Publish(object notification, CancellationToken cancellationToken = default) { published.Add(notification); return Task.CompletedTask; }
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification
            => Publish((object)notification!, cancellationToken);
    }

    [Fact]
    public void Service_bus_messages_carry_id_subject_and_time()
    {
        var message = Message();
        var outgoing = ServiceBusMessages.ToServiceBus(message);
        Assert.Equal((message.Id.ToString(), "orders.placed"), (outgoing.MessageId, outgoing.Subject));

        var received = ServiceBusModelFactory.ServiceBusReceivedMessage(outgoing.Body, outgoing.MessageId, subject: outgoing.Subject,
            properties: outgoing.ApplicationProperties);
        var back = ServiceBusMessages.FromServiceBus(received);
        Assert.Equal((message.Id, message.Name, message.Body), (back.Id, back.Name, back.Body));
        Assert.Equal(message.OccurredAt, back.OccurredAt, TimeSpan.FromSeconds(1));
    }

    /// <summary>Runs against a real broker when IRONNET_RABBITMQ is set (amqp://guest:guest@localhost:5672/).</summary>
    [Fact]
    public async Task RabbitMq_round_trip_with_retry_and_dead_letter()
    {
        string? uri = Environment.GetEnvironmentVariable("IRONNET_RABBITMQ");
        if (string.IsNullOrEmpty(uri)) return;

        string queue = $"billing-test-{Guid.NewGuid():N}";
        string exchange = $"ironnet-test-{Guid.NewGuid():N}";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:RabbitMq:ConnectionString"] = uri,
            ["IronNet:Services:RabbitMq:Exchange"] = exchange,
            ["IronNet:Services:RabbitMq:Queue"] = queue,
            ["IronNet:Services:RabbitMq:MaxAttempts"] = "3"
        }).Build();

        await using var services = Build(_db, s => s.AddIronNetRabbitMqPublisher(config).AddIronNetRabbitMqConsumer<BillingContext>(config));
        foreach (var hosted in services.GetServices<IHostedService>()) await hosted.StartAsync(default);
        try
        {
            // The consumer declares and binds its queue before anything is published.
            var probe = new ConnectionFactory { Uri = new Uri(uri) };
            await using (var conn = await probe.CreateConnectionAsync())
            await using (var ch = await conn.CreateChannelAsync())
            {
                for (int i = 0; i < 50 && (await ch.QueueDeclarePassiveAsync(queue).ContinueWith(t => !t.IsFaulted)) == false; i++) await Task.Delay(100);
            }
            await Task.Delay(300);

            var bus = services.GetRequiredService<IMessageBus>();
            services.GetRequiredService<Failures>().Remaining = 1;
            var first = Message();
            await bus.PublishAsync(first);
            await bus.PublishAsync(first);   // a duplicate from a publisher retry
            await Until(async () => await CountIn(services) == 1);

            // Always failing: retried up to MaxAttempts, then dead-lettered.
            services.GetRequiredService<Failures>().Remaining = 100;
            await bus.PublishAsync(Message());
            await using var connection = await probe.CreateConnectionAsync();
            await using var channel = await connection.CreateChannelAsync();
            await Until(async () => (await channel.QueueDeclarePassiveAsync($"{queue}.dead")).MessageCount == 1, seconds: 30);
            Assert.Equal(1, await CountIn(services));

            await channel.QueueDeleteAsync(queue);
            await channel.QueueDeleteAsync($"{queue}.dead");
            await channel.ExchangeDeleteAsync(exchange);
        }
        finally
        {
            foreach (var hosted in services.GetServices<IHostedService>()) await hosted.StopAsync(default);
        }
    }

    private static async Task<int> CountIn(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BillingContext>().Invoices.CountAsync();
    }

    private static async Task Until(Func<Task<bool>> condition, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(100);
        }
    }
}
