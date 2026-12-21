using IronNet.Behaviors;
using IronNet.Caching.Memory;
using IronNet.Caching.Redis;
using IronNet.Core.Attributes;
using IronNet.Core.Locking;
using MediatR;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace IronNet.Tests;

public class DistributedLockTests
{
    [Fact]
    public async Task Only_one_holder_and_release_frees_it()
    {
        var locks = new MemoryDistributedLock();
        var first = await locks.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(10));
        Assert.NotNull(first);
        Assert.Null(await locks.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(10)));
        Assert.NotNull(await locks.TryAcquireAsync("orders:2", TimeSpan.FromSeconds(10)));

        await first!.DisposeAsync();
        var second = await locks.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(10));
        Assert.NotNull(second);
        Assert.True(second!.FencingToken > first.FencingToken);
    }

    [Fact]
    public async Task Waiter_gets_the_lock_when_it_is_released()
    {
        var locks = new MemoryDistributedLock();
        var first = (await locks.TryAcquireAsync("job", TimeSpan.FromSeconds(10)))!;
        var waiting = locks.TryAcquireAsync("job", TimeSpan.FromSeconds(10), wait: TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        await first.DisposeAsync();
        Assert.NotNull(await waiting);
    }

    [Fact]
    public async Task Expired_holder_cannot_release_or_extend_the_next_holders_lock()
    {
        var time = new ManualTime();
        var locks = new MemoryDistributedLock(time);
        var first = (await locks.TryAcquireAsync("stock", TimeSpan.FromSeconds(3)))!;
        time.Advance(TimeSpan.FromSeconds(5));           // expired: the process paused, no renewal ran
        var second = await locks.TryAcquireAsync("stock", TimeSpan.FromSeconds(3));
        Assert.NotNull(second);

        Assert.False(await first.ExtendAsync());
        Assert.True(first.Lost.IsCancellationRequested);
        await first.DisposeAsync();                       // must not delete the second holder's lock
        Assert.Null(await locks.TryAcquireAsync("stock", TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task Handle_renews_itself_while_held()
    {
        var locks = new MemoryDistributedLock();
        // 2 s, not less: renewal runs every third of the lifetime, and on a busy CI runner a
        // shorter period can be delayed past the expiry, which is a slow machine, not a bug.
        await using var handle = (await locks.TryAcquireAsync("long", TimeSpan.FromSeconds(2)))!;
        await Task.Delay(5000);                           // well past the lifetime
        Assert.False(handle.Lost.IsCancellationRequested);
        Assert.Null(await locks.TryAcquireAsync("long", TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task AcquireAsync_throws_409()
    {
        var locks = new MemoryDistributedLock();
        await using var held = await locks.AcquireAsync("x", TimeSpan.FromSeconds(5));
        var ex = await Assert.ThrowsAsync<LockNotAcquiredException>(() => locks.AcquireAsync("x", TimeSpan.FromSeconds(5)));
        Assert.Equal(409, ex.StatusCode);
    }

    [SingleInstance("orders:{OrderId}")]
    public class Charge : IRequest<string> { public int OrderId { get; set; } }

    [Fact]
    public async Task SingleInstance_refuses_a_second_request_with_the_same_key()
    {
        var locks = new MemoryDistributedLock();
        var behavior = new SingleInstanceBehavior<Charge, string>(locks);
        var gate = new TaskCompletionSource();
        var running = behavior.Handle(new Charge { OrderId = 7 }, async _ => { await gate.Task; return "charged"; }, default);

        await Assert.ThrowsAsync<LockNotAcquiredException>(() =>
            behavior.Handle(new Charge { OrderId = 7 }, _ => Task.FromResult("twice"), default));
        Assert.Equal("other", await behavior.Handle(new Charge { OrderId = 8 }, _ => Task.FromResult("other"), default));

        gate.SetResult();
        Assert.Equal("charged", await running);
        Assert.Equal("again", await behavior.Handle(new Charge { OrderId = 7 }, _ => Task.FromResult("again"), default));
    }

    [Fact]
    public async Task SingleInstance_without_a_lock_service_says_what_to_register()
    {
        var behavior = new SingleInstanceBehavior<Charge, string>();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => behavior.Handle(new Charge(), _ => Task.FromResult(""), default));
        Assert.Contains("AddIronNetRedisCache", ex.Message);
    }

    /// <summary>Runs against a real Redis when IRONNET_REDIS is set (localhost:6379).</summary>
    [Fact]
    public async Task Redis_lock_round_trip()
    {
        string? connection = Environment.GetEnvironmentVariable("IRONNET_REDIS");
        if (string.IsNullOrEmpty(connection)) return;

        await using var redis = await ConnectionMultiplexer.ConnectAsync(connection);
        var options = Options.Create(new RedisOptions { KeyPrefix = $"test-{Guid.NewGuid():N}:" });
        var a = new RedisDistributedLock(redis, options);
        var b = new RedisDistributedLock(redis, options);

        var first = await a.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(2));
        Assert.NotNull(first);
        Assert.Null(await b.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(2)));
        await Task.Delay(3000);                           // renewed past its lifetime
        Assert.False(first!.Lost.IsCancellationRequested);
        Assert.Null(await b.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(2)));

        var waiting = b.TryAcquireAsync("orders:1", TimeSpan.FromSeconds(2), wait: TimeSpan.FromSeconds(5));
        await first.DisposeAsync();
        var second = await waiting;
        Assert.NotNull(second);
        Assert.True(second!.FencingToken > first.FencingToken);
        await second.DisposeAsync();
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
