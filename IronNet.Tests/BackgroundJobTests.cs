using IronNet.BackgroundJobs;
using IronNet.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IronNet.Tests;

public record SendReport(string To) : IBackgroundJob;
public class NightlyCleanup : IBackgroundJob;

public class JobLog
{
    public List<string> Runs { get; } = [];
    public int FailuresLeft { get; set; }
}

public class SendReportHandler(JobLog log) : IBackgroundJobHandler<SendReport>
{
    public Task ExecuteAsync(SendReport job, CancellationToken cancellationToken)
    {
        if (log.FailuresLeft-- > 0) throw new InvalidOperationException("smtp down");
        lock (log) log.Runs.Add(job.To);
        return Task.CompletedTask;
    }
}

public class NightlyCleanupHandler(JobLog log) : IBackgroundJobHandler<NightlyCleanup>
{
    public Task ExecuteAsync(NightlyCleanup job, CancellationToken cancellationToken)
    {
        lock (log) log.Runs.Add("cleanup");
        return Task.CompletedTask;
    }
}

public class JobsContext(DbContextOptions<JobsContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetBackgroundJobs();
}

public class CronTests
{
    private static DateTime Utc(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("0 3 * * *", "2026-01-01T10:00", "2026-01-02T03:00")]
    [InlineData("*/15 * * * *", "2026-01-01T10:07", "2026-01-01T10:15")]
    [InlineData("0 9 * * 1-5", "2026-01-02T10:00", "2026-01-05T09:00")] // Friday → Monday
    [InlineData("0 0 1 */3 *", "2026-02-10T00:00", "2026-04-01T00:00")]
    [InlineData("30 8 15 * 0", "2026-01-01T00:00", "2026-01-04T08:30")] // 15th OR Sunday
    public void Next_occurrence(string cron, string after, string expected)
        => Assert.Equal(DateTime.Parse(expected + ":00Z").ToUniversalTime(),
            CronExpression.Parse(cron).GetNextOccurrence(DateTime.Parse(after + ":00Z").ToUniversalTime()));

    [Fact]
    public void Time_zone_is_respected()
    {
        var istanbul = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Turkey Standard Time" : "Europe/Istanbul");
        Assert.Equal(Utc(2026, 1, 2, 0, 0), CronExpression.Parse("0 3 * * *").GetNextOccurrence(Utc(2026, 1, 1, 10, 0), istanbul));
    }

    [Theory]
    [InlineData("* * *")]
    [InlineData("60 * * * *")]
    [InlineData("5-1 * * * *")]
    public void Invalid_expressions_are_rejected(string cron)
        => Assert.Throws<FormatException>(() => CronExpression.Parse(cron));

    [Fact]
    public void Impossible_dates_return_null()
        => Assert.Null(CronExpression.Parse("0 0 30 2 *").GetNextOccurrence(Utc(2026, 1, 1, 0, 0)));
}

public class BackgroundJobTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 2, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (ServiceProvider Provider, BackgroundJobWorker Worker, JobLog Log, Clock Clock) Build(Action<BackgroundJobBuilder>? configure = null, int maxAttempts = 5)
    {
        var clock = new Clock();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<JobLog>();
        services.AddIronNetBackgroundJobs(null, jobs =>
        {
            jobs.AddHandlersFromAssembly(typeof(BackgroundJobTests).Assembly);
            configure?.Invoke(jobs);
        });
        services.Configure<BackgroundJobOptions>(o => o.MaxAttempts = maxAttempts);

        var provider = services.BuildServiceProvider();
        var worker = provider.GetServices<IHostedService>().OfType<BackgroundJobWorker>().Single();
        return (provider, worker, provider.GetRequiredService<JobLog>(), clock);
    }

    [Fact]
    public async Task Queued_and_delayed_jobs_run_when_due()
    {
        var (provider, worker, log, clock) = Build();
        var queue = provider.CreateScope().ServiceProvider.GetRequiredService<IBackgroundJobQueue>();

        await queue.EnqueueAsync(new SendReport("now@x"));
        await queue.ScheduleAsync(new SendReport("later@x"), TimeSpan.FromHours(1));
        // ScheduleAsync's default uses the real clock; enqueue relative to the test clock instead.
        await queue.EnqueueAsync(new SendReport("in-an-hour@x"), clock.Now.AddHours(1));

        await worker.RunDueAsync(default);
        Assert.Equal(["now@x"], log.Runs);

        clock.Now = clock.Now.AddHours(2);
        await worker.RunDueAsync(default);
        Assert.Contains("in-an-hour@x", log.Runs);
    }

    [Fact]
    public async Task Failures_are_retried_then_dead_lettered()
    {
        var (provider, worker, log, clock) = Build(maxAttempts: 2);
        var store = (InMemoryBackgroundJobStore)provider.GetRequiredService<IBackgroundJobStore>();
        log.FailuresLeft = 1;
        await provider.CreateScope().ServiceProvider.GetRequiredService<IBackgroundJobQueue>().EnqueueAsync(new SendReport("a@x"));

        await worker.RunDueAsync(default);
        Assert.Empty(log.Runs);
        Assert.Equal(1, store.Jobs.Single().Attempts);

        clock.Now = clock.Now.AddMinutes(5);
        await worker.RunDueAsync(default);
        Assert.Equal(["a@x"], log.Runs);

        log.FailuresLeft = 10;
        await provider.CreateScope().ServiceProvider.GetRequiredService<IBackgroundJobQueue>().EnqueueAsync(new SendReport("b@x"));
        for (int i = 0; i < 3; i++)
        {
            clock.Now = clock.Now.AddHours(1);
            await worker.RunDueAsync(default);
        }
        Assert.NotNull(store.Jobs.Single(j => j.Payload.Contains("b@x")).DeadLetteredAt);
    }

    [Fact]
    public async Task Recurring_occurrence_is_queued_once_even_with_two_instances()
    {
        var (provider, worker, log, clock) = Build(jobs => jobs.AddRecurring<NightlyCleanup>("cleanup", "0 3 * * *"));
        var store = provider.GetRequiredService<IBackgroundJobStore>();
        var other = new BackgroundJobWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<BackgroundJobOptions>>(),
            provider.GetServices<RecurringJob>(), clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BackgroundJobWorker>.Instance);

        clock.Now = clock.Now.AddHours(1).AddMinutes(1); // 03:01
        await worker.ScheduleRecurringAsync(default);
        await other.ScheduleRecurringAsync(default);
        await worker.RunDueAsync(default);

        Assert.Equal(["cleanup"], log.Runs);
        Assert.Single(((InMemoryBackgroundJobStore)store).Jobs);
    }

    [Fact]
    public async Task Entity_framework_store_round_trip()
    {
        await using var context = new JobsContext(new DbContextOptionsBuilder<JobsContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var store = new EfBackgroundJobStore<JobsContext>(context);
        var now = DateTime.UtcNow;
        var record = new BackgroundJobRecord { Id = Guid.NewGuid(), Type = "t", Payload = "{}", CreatedAt = now, RunAt = now };

        Assert.True(await store.AddAsync(record, default));
        Assert.False(await store.AddAsync(new BackgroundJobRecord { Id = record.Id, Type = "t", Payload = "{}" }, default));

        var claimed = await store.ClaimDueAsync(10, now, TimeSpan.FromMinutes(1), default);
        Assert.Single(claimed);
        Assert.Empty(await store.ClaimDueAsync(10, now, TimeSpan.FromMinutes(1), default));

        await store.CompleteAsync(record.Id, now, default);
        Assert.Empty(await store.ClaimDueAsync(10, now.AddHours(1), TimeSpan.FromMinutes(1), default));
    }
}
