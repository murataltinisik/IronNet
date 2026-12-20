using IronNet.Core.Sagas;
using IronNet.Data.Sagas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IronNet.Tests;

public class SagaContextDb(DbContextOptions<SagaContextDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetSagas();
}

public class OrderData
{
    public Guid OrderId { get; set; }
    public bool Paid { get; set; }
    public string? PaymentRef { get; set; }
}

/// <summary>What the test sagas did, in order, and which steps should fail.</summary>
public class SagaLog
{
    public List<string> Calls { get; } = [];
    public Dictionary<string, int> FailTimes { get; } = [];
    public HashSet<string> Abort { get; } = [];

    public Task Call(SagaContext context, string what)
    {
        Calls.Add(what);
        if (Abort.Contains(what)) context.Abort($"{what} declined");
        if (FailTimes.TryGetValue(what, out int left) && left > 0)
        {
            FailTimes[what] = left - 1;
            throw new InvalidOperationException($"{what} is down");
        }
        return Task.CompletedTask;
    }
}

public sealed class OrderSaga(SagaLog log) : Saga<OrderData>
{
    protected override void Define(SagaDefinition<OrderData> saga)
    {
        saga.Step("reserve").Do((c, _) => log.Call(c, "reserve")).Compensate((c, _) => log.Call(c, "release"));
        saga.Step("charge")
            .Do((c, _) => { c.Data.PaymentRef = c.IdempotencyKey; return log.Call(c, "charge"); })
            .Compensate((c, _) => log.Call(c, "refund"))
            .Retry(3, TimeSpan.Zero);
        saga.WaitFor("shipped", TimeSpan.FromHours(1), (c, payload, _) =>
        {
            c.Data.Paid = payload.GetProperty("ok").GetBoolean();
            return log.Call(c, "shipped");
        });
        saga.Step("notify").Do((c, _) => log.Call(c, "notify")).Retry(2, TimeSpan.Zero);
    }
}

public class SagaTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        public Clock Clock { get; } = new();
        public SagaLog Log { get; } = new();

        private readonly Microsoft.Data.Sqlite.SqliteConnection? _sqlite;

        /// <param name="sqlite">A real SQL database: the set-based claim and its signal subquery run as SQL.</param>
        public Fixture(bool sqlite = false)
        {
            string db = Guid.NewGuid().ToString();
            var services = new ServiceCollection();
            if (sqlite)
            {
                _sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
                _sqlite.Open();
                services.AddDbContext<SagaContextDb>(o => o.UseSqlite(_sqlite));
            }
            else services.AddDbContext<SagaContextDb>(o => o.UseInMemoryDatabase(db));
            services.AddSingleton(Log);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddIronNetSagas<SagaContextDb>(null, typeof(OrderSaga).Assembly);
            _services = services.BuildServiceProvider();
            if (sqlite)
            {
                using var scope = _services.CreateScope();
                scope.ServiceProvider.GetRequiredService<SagaContextDb>().Database.EnsureCreated();
            }
        }

        public async Task<T> In<T>(Func<IServiceProvider, Task<T>> work)
        {
            await using var scope = _services.CreateAsyncScope();
            var result = await work(scope.ServiceProvider);
            await scope.ServiceProvider.GetRequiredService<SagaContextDb>().SaveChangesAsync();
            return result;
        }

        public Task<Guid> Start(string? key = null) => In(sp => sp.GetRequiredService<ISagaRunner>()
            .StartAsync<OrderSaga>(new OrderData { OrderId = Guid.NewGuid() }, key));

        public Task<int> Round() => In(sp => sp.GetRequiredService<SagaProcessor<SagaContextDb>>().ProcessAsync());

        public Task<SagaState?> State(Guid id) => In(sp => sp.GetRequiredService<ISagaRunner>().GetAsync(id));

        public Task Signal(Guid id, bool ok) => In<bool>(async sp =>
        {
            await sp.GetRequiredService<ISagaRunner>().SignalAsync(id, "shipped", new { ok });
            return true;
        });

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            _sqlite?.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runs_the_steps_waits_for_the_signal_and_completes(bool sqlite)
    {
        await using var f = new Fixture(sqlite);
        var id = await f.Start("order-1");

        await f.Round();
        var waiting = await f.State(id);
        Assert.Equal(SagaStatus.Waiting, waiting!.Status);
        Assert.Equal("shipped", waiting.Step);
        Assert.Contains($"\"paymentRef\":\"{id:N}-charge\"", waiting.Data);

        Assert.Equal(0, await f.Round());                 // nothing due without the signal
        await f.Signal(id, ok: true);
        await f.Round();

        var done = await f.State(id);
        Assert.Equal(SagaStatus.Completed, done!.Status);
        Assert.Contains("\"paid\":true", done.Data);
        Assert.Equal(["reserve", "charge", "shipped", "notify"], f.Log.Calls);
    }

    [Fact]
    public async Task A_failing_step_is_retried_then_the_done_steps_are_compensated_in_reverse()
    {
        await using var f = new Fixture();
        f.Log.FailTimes["charge"] = 5;                    // more than Retry(3)
        var id = await f.Start();

        for (int i = 0; i < 4; i++) await f.Round();

        var state = await f.State(id);
        Assert.Equal(SagaStatus.Compensated, state!.Status);
        Assert.Equal(["reserve", "charge", "charge", "charge", "release"], f.Log.Calls);
    }

    [Fact]
    public async Task A_step_that_recovers_within_its_retries_continues()
    {
        await using var f = new Fixture();
        f.Log.FailTimes["charge"] = 2;
        var id = await f.Start();
        for (int i = 0; i < 3; i++) await f.Round();
        Assert.Equal(SagaStatus.Waiting, (await f.State(id))!.Status);
        Assert.DoesNotContain("release", f.Log.Calls);
    }

    [Fact]
    public async Task Abort_compensates_without_retrying()
    {
        await using var f = new Fixture();
        f.Log.Abort.Add("charge");
        var id = await f.Start();
        await f.Round();
        var state = await f.State(id);
        Assert.Equal(SagaStatus.Compensated, state!.Status);
        Assert.Contains("charge declined", state.LastError);
        Assert.Equal(["reserve", "charge", "release"], f.Log.Calls);
    }

    [Fact]
    public async Task A_missing_signal_times_out_and_compensates()
    {
        await using var f = new Fixture();
        var id = await f.Start();
        await f.Round();
        f.Clock.Now += TimeSpan.FromHours(2);
        await f.Round();
        Assert.Equal(SagaStatus.Compensated, (await f.State(id))!.Status);
        Assert.Equal(["reserve", "charge", "refund", "release"], f.Log.Calls);
    }

    [Fact]
    public async Task A_compensation_that_keeps_failing_marks_the_saga_failed()
    {
        await using var f = new Fixture();
        f.Log.Abort.Add("notify");
        f.Log.FailTimes["refund"] = 100;
        var id = await f.Start();
        await f.Round();
        await f.Signal(id, ok: true);
        for (int i = 0; i < 12; i++) { f.Clock.Now += TimeSpan.FromHours(2); await f.Round(); }
        var state = await f.State(id);
        Assert.Equal(SagaStatus.Failed, state!.Status);
        Assert.Contains("compensate charge", state.LastError);
        Assert.DoesNotContain("release", f.Log.Calls);   // stopped where it could not undo
    }

    [Fact]
    public async Task One_saga_per_correlation_key()
    {
        await using var f = new Fixture();
        await f.Start("order-7");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start("order-7"));
        var found = await f.In(sp => sp.GetRequiredService<ISagaRunner>().SignalAsync<OrderSaga>("order-7", "shipped", new { ok = true }));
        Assert.True(found);
        Assert.False(await f.In(sp => sp.GetRequiredService<ISagaRunner>().SignalAsync<OrderSaga>("nope", "shipped")));
    }
}
