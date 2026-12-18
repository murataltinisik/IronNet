using IronNet.Core.Events;
using IronNet.Data.Conventions;
using IronNet.Data.Outbox;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public record ProductRenamed(Guid ProductId, string Name) : IDomainEvent;

public class OutboxContext(DbContextOptions<OutboxContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyIronNetOutbox().ApplyIronNetConventions();
}

public class OutboxTests
{
    private sealed class RecordingPublisher(int failures = 0) : IPublisher
    {
        private int _failures = failures;
        public List<object> Published { get; } = [];

        public Task Publish(object notification, CancellationToken cancellationToken = default)
        {
            if (_failures-- > 0) throw new InvalidOperationException("handler down");
            Published.Add(notification);
            return Task.CompletedTask;
        }

        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification
            => Publish((object)notification!, cancellationToken);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static OutboxContext NewContext() => new(new DbContextOptionsBuilder<OutboxContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).UseIronNet().Options);

    private static OutboxProcessor<OutboxContext> Processor(OutboxContext context, IPublisher publisher, TimeProvider time, int maxAttempts = 3)
        => new(context, publisher, Options.Create(new OutboxOptions { MaxAttempts = maxAttempts }), NullLogger<OutboxProcessor<OutboxContext>>.Instance, time);

    [Fact]
    public async Task Events_are_stored_with_the_change_and_published_once()
    {
        await using var context = NewContext();
        var product = new Product { Id = Guid.NewGuid(), Name = "new" };
        product.AddDomainEvent(new ProductRenamed(product.Id, "new"));
        context.Add(product);
        await context.SaveChangesAsync();

        Assert.Empty(product.DomainEvents);
        Assert.Equal(1, await context.Set<OutboxMessage>().CountAsync());

        var publisher = new RecordingPublisher();
        var processor = Processor(context, publisher, TimeProvider.System);

        Assert.Equal(1, await processor.ProcessAsync());
        Assert.Equal(0, await processor.ProcessAsync());
        Assert.Equal(new ProductRenamed(product.Id, "new"), Assert.Single(publisher.Published));
    }

    [Fact]
    public async Task Failures_back_off_and_end_in_dead_letter()
    {
        await using var context = NewContext();
        var product = new Product { Id = Guid.NewGuid(), Name = "x" };
        product.AddDomainEvent(new ProductRenamed(product.Id, "x"));
        context.Add(product);
        await context.SaveChangesAsync();

        var clock = new Clock();
        var processor = Processor(context, new RecordingPublisher(failures: 100), clock);

        await processor.ProcessAsync();
        var message = await context.Set<OutboxMessage>().SingleAsync();
        Assert.Equal(1, message.Attempts);
        Assert.Equal(0, await processor.ProcessAsync()); // not due yet

        clock.Now = clock.Now.AddHours(2);
        await processor.ProcessAsync();
        clock.Now = clock.Now.AddHours(2);
        await processor.ProcessAsync();

        Assert.NotNull(message.DeadLetteredAt);
        clock.Now = clock.Now.AddHours(2);
        Assert.Equal(0, await processor.ProcessAsync());
    }

    [Fact]
    public async Task Without_an_outbox_mapping_raising_events_fails_loudly()
    {
        await using var context = new ShopContext(new DbContextOptionsBuilder<ShopContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).UseIronNet().Options);
        var product = new Product { Id = Guid.NewGuid() };
        product.AddDomainEvent(new ProductRenamed(product.Id, "x"));
        context.Add(product);

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public void Only_domain_event_types_are_deserialized()
        => Assert.Throws<InvalidOperationException>(() => OutboxSerializer.ToEvent(new OutboxMessage
        {
            Type = "System.IO.FileInfo, System.Private.CoreLib",
            Content = "{}"
        }));
}
