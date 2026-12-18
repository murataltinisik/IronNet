using Hangfire;
using Hangfire.InMemory;
using Hangfire.Storage;
using IronNet.BackgroundJobs.Hangfire;
using IronNet.Core.Jobs;
using IronNet.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IronNet.Tests.HangfireJobs;

public sealed record InvoiceJob(int InvoiceId) : IBackgroundJob;
public sealed record NightlyCleanup : IBackgroundJob;
public sealed record BrokenJob : IBackgroundJob;

public sealed class InvoiceHandler : IBackgroundJobHandler<InvoiceJob>
{
    public static readonly TaskCompletionSource<int> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task ExecuteAsync(InvoiceJob job, CancellationToken cancellationToken)
    {
        Done.TrySetResult(job.InvoiceId);
        return Task.CompletedTask;
    }
}

public sealed class NightlyCleanupHandler : IBackgroundJobHandler<NightlyCleanup>
{
    public Task ExecuteAsync(NightlyCleanup job, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class BrokenHandler : IBackgroundJobHandler<BrokenJob>
{
    public Task ExecuteAsync(BrokenJob job, CancellationToken cancellationToken) => throw new InvalidOperationException("broken");
}

public sealed class HangfireTests : IDisposable
{
    private readonly InMemoryStorage _storage = new();
    private readonly TestClock _clock = new(DateTimeOffset.UtcNow);
    private readonly ServiceProvider _services;

    public HangfireTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<JobStorage>(_storage);
        services.AddSingleton<IBackgroundJobClient>(new BackgroundJobClient(_storage));
        services.AddSingleton<IRecurringJobManager>(new RecurringJobManager(_storage));
        services.AddIronNetHangfireJobs(jobs => jobs
            .AddHandlersFromAssembly(typeof(InvoiceHandler).Assembly)
            .AddRecurring<NightlyCleanup>("nightly-cleanup", "30 3 * * *", TimeZoneInfo.Utc));
        _services = services.BuildServiceProvider();
    }

    private sealed class Activator(IServiceProvider services) : JobActivator
    {
        public override object ActivateJob(Type jobType) => ActivatorUtilities.CreateInstance(services, jobType);
    }

    [Fact]
    public async Task Queued_jobs_run_their_ironnet_handler_on_a_hangfire_server()
    {
        using var scope = _services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IBackgroundJobQueue>();
        Assert.IsType<HangfireJobQueue>(queue);

        Guid id = await queue.EnqueueAsync(new InvoiceJob(42));
        Assert.NotEqual(Guid.Empty, id);

        using var server = new BackgroundJobServer(new BackgroundJobServerOptions
        {
            Activator = new Activator(_services),
            SchedulePollingInterval = TimeSpan.FromMilliseconds(100),
            WorkerCount = 1
        }, _storage);

        Assert.Same(InvoiceHandler.Done.Task, await Task.WhenAny(InvoiceHandler.Done.Task, Task.Delay(TimeSpan.FromSeconds(15))));
        Assert.Equal(42, await InvoiceHandler.Done.Task);
    }

    [Fact]
    public async Task Delays_use_the_injected_clock_and_become_hangfire_schedules()
    {
        using var scope = _services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IBackgroundJobQueue>();

        await queue.ScheduleAsync(new InvoiceJob(1), TimeSpan.FromHours(1));
        await queue.EnqueueAsync(new InvoiceJob(2), runAt: _clock.GetUtcNow().AddMinutes(-1));

        IMonitoringApi monitor = _storage.GetMonitoringApi();
        Assert.Equal(1, monitor.ScheduledCount());
        Assert.Equal(1, monitor.EnqueuedCount("default"));
    }

    [Fact]
    public async Task Recurring_jobs_are_registered_with_hangfire_at_startup()
    {
        foreach (var hosted in _services.GetServices<IHostedService>()) await hosted.StartAsync(CancellationToken.None);

        using IStorageConnection connection = _storage.GetConnection();
        RecurringJobDto job = Assert.Single(connection.GetRecurringJobs());
        Assert.Equal("nightly-cleanup", job.Id);
        Assert.Equal("30 3 * * *", job.Cron);
        Assert.Equal(typeof(HangfireJobRunner<NightlyCleanup>), job.Job.Type);
    }

    [Fact]
    public async Task Handler_failures_reach_hangfire_for_its_retries()
    {
        var runner = ActivatorUtilities.CreateInstance<HangfireJobRunner<BrokenJob>>(_services);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Guid.NewGuid(), new BrokenJob(), CancellationToken.None));
    }

    public void Dispose()
    {
        _services.Dispose();
        _storage.Dispose();
    }
}
