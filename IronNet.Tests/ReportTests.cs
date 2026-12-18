using System.Runtime.CompilerServices;
using System.Text;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.DataExchange;
using IronNet.Reports;
using IronNet.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace IronNet.Tests.Reporting;

public sealed record SaleRow(string Product, decimal Amount);

public sealed class Sales
{
    public List<(DateTime At, string Product, decimal Amount)> Rows { get; } = [];
}

public sealed class SalesReport(Sales sales) : Report<SaleRow>
{
    public override string Name => "sales";
    public override string? Permission => "Reports.Sales";

    public override async IAsyncEnumerable<SaleRow> RowsAsync(ReportContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var row in sales.Rows.Where(r => (context.From is null || r.At > context.From) && r.At <= context.To))
        {
            if (context.Parameters.TryGetValue("product", out var only) && only != row.Product) continue;
            yield return new SaleRow(row.Product, row.Amount);
        }
        await Task.CompletedTask;
    }
}

public class ReportContextDb(DbContextOptions<ReportContextDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetReports();
}

public class ReportTests : IAsyncLifetime
{
    private readonly SqliteConnection _db = new("DataSource=:memory:");
    private readonly TestClock _clock = new(new DateTimeOffset(2027, 3, 1, 4, 0, 0, TimeSpan.Zero));
    private readonly TestUser _user = new();
    private readonly TestMailbox _mail = new();
    private readonly Sales _sales = new();
    private ServiceProvider _services = null!;
    private TestJobQueue _queue = null!;

    public async Task InitializeAsync()
    {
        await _db.OpenAsync();
        _queue = new TestJobQueue(_clock);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:Reports:AllowedRecipientDomains:0"] = "example.com",
            ["IronNet:Services:Reports:MaxRows"] = "50",
            ["IronNet:Services:Reports:DisableAfterFailures"] = "2"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<ICurrentUserService>(_user);
        services.AddSingleton<ILocalizationService, TestLocalization>();
        services.AddSingleton<IMailService>(_mail);
        services.AddSingleton<IBackgroundJobQueue>(_queue);
        services.AddSingleton(_sales);
        services.AddIronNetDataExchange();
        services.AddDbContext<ReportContextDb>(o => o.UseSqlite(_db));
        services.AddIronNetReports<ReportContextDb>(configuration, typeof(SalesReport).Assembly);
        _services = services.BuildServiceProvider();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReportContextDb>().Database.EnsureCreatedAsync();
        _user.SignIn(TestUser.NewId(), permissions: ["Reports.Sales"]);
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _db.DisposeAsync();
    }

    private async Task<T> With<T>(Func<IReportService, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IReportService>());
    }

    private Task<int> Tick()
    {
        var scheduler = (ReportScheduler<ReportContextDb>)_services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Single();
        return scheduler.QueueDueAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_report_runs_on_demand_with_parameters()
    {
        _sales.Rows.Add((_clock.GetUtcNow().UtcDateTime.AddHours(-1), "Matkap", 120));
        _sales.Rows.Add((_clock.GetUtcNow().UtcDateTime.AddHours(-1), "Vida", 3));
        var file = await With(s => s.RunAsync("SALES", DataFormat.Csv, new Dictionary<string, string> { ["product"] = "Vida" }));
        var csv = Encoding.UTF8.GetString(file.Content);
        Assert.Contains("Vida", csv);
        Assert.DoesNotContain("Matkap", csv);
        Assert.Equal("sales-20270301-0400.csv", file.FileName);
        Assert.Single(await With(s => Task.FromResult(s.Available())));

        _user.SignIn(TestUser.NewId());
        await Assert.ThrowsAsync<ForbiddenException>(() => With(s => s.RunAsync("sales", DataFormat.Csv)));
        Assert.Empty(await With(s => Task.FromResult(s.Available())));
        await Assert.ThrowsAsync<NotFoundException>(() => With(s => s.RunAsync("nope", DataFormat.Csv)));
    }

    [Fact]
    public async Task A_subscription_is_delivered_by_mail_once_per_occurrence()
    {
        var schedule = await With(s => s.ScheduleAsync(new ScheduleRequest("sales", "0 8 * * *", ["boss@example.com", "BOSS@example.com"], DataFormat.Xlsx, "Europe/Istanbul", Language: "tr")));
        Assert.Equal(new DateTime(2027, 3, 1, 5, 0, 0), schedule.NextRunAt); // 08:00 Istanbul
        Assert.Equal("boss@example.com", schedule.Recipients);

        Assert.Equal(0, await Tick());
        _sales.Rows.Add((new DateTime(2027, 3, 1, 4, 30, 0), "Matkap", 120));
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, await Tick());
        Assert.Equal(0, await Tick()); // claimed: not queued again
        await _queue.RunDueAsync(_services);

        var mail = Assert.Single(_mail.Sent);
        Assert.Equal(["boss@example.com"], mail.To);
        var attachment = Assert.Single(mail.Attachments);
        Assert.EndsWith(".xlsx", attachment.FileName);
        Assert.Equal("Reports.Mail.Subject", mail.Subject);

        var saved = Assert.Single(await With(s => s.SchedulesAsync()));
        Assert.Equal(new DateTime(2027, 3, 2, 5, 0, 0), saved.NextRunAt);
        Assert.NotNull(saved.LastRunAt);
        Assert.Null(saved.LastError);
    }

    [Fact]
    public async Task Bad_schedules_and_recipients_are_refused()
    {
        async Task<SafeException> Refused(ScheduleRequest r) => await Assert.ThrowsAnyAsync<SafeException>(() => With(s => s.ScheduleAsync(r)));
        Assert.Equal("Exceptions.Report.InvalidSchedule", (await Refused(new("sales", "*/5 * * * *", ["a@example.com"]))).Message);
        Assert.Equal("Exceptions.Report.InvalidSchedule", (await Refused(new("sales", "not cron", ["a@example.com"]))).Message);
        Assert.Equal("Exceptions.Report.InvalidSchedule", (await Refused(new("sales", "0 8 * * *", ["a@example.com"], TimeZone: "Mars/Base"))).Message);
        Assert.Equal("Exceptions.Report.InvalidRecipient", (await Refused(new("sales", "0 8 * * *", ["me@gmail.com"]))).Message);
        Assert.Equal("Exceptions.Report.InvalidRecipient", (await Refused(new("sales", "0 8 * * *", ["Boss <boss@example.com>"]))).Message);
        Assert.Equal("Exceptions.Report.InvalidRecipient", (await Refused(new("sales", "0 8 * * *", []))).Message);
    }

    [Fact]
    public async Task Subscriptions_belong_to_their_owner()
    {
        var schedule = await With(s => s.ScheduleAsync(new ScheduleRequest("sales", "0 8 * * 1", ["a@example.com"])));
        var owner = _user.UserId!;
        _user.SignIn(TestUser.NewId(), permissions: ["Reports.Sales"]);
        Assert.Empty(await With(s => s.SchedulesAsync()));
        await Assert.ThrowsAsync<NotFoundException>(() => With(async s => { await s.DeleteAsync(schedule.Id); return 0; }));

        _user.SignIn(owner, permissions: ["Reports.Sales"]);
        await With(async s => { await s.SetEnabledAsync(schedule.Id, false); return 0; });
        _clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(0, await Tick());
        await With(async s => { await s.DeleteAsync(schedule.Id); return 0; });
        Assert.Empty(await With(s => s.SchedulesAsync()));
    }

    private sealed class Revoked : IReportAccess
    {
        public Task<bool> CanRunAsync(string userId, Report report, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    [Fact]
    public async Task Too_large_reports_fail_and_switch_off_after_repeated_failures()
    {
        for (var i = 0; i < 60; i++) _sales.Rows.Add((new DateTime(2027, 3, 1, 5, 0, 0), "Vida", i));
        await Assert.ThrowsAnyAsync<SafeException>(() => With(s => s.RunAsync("sales", DataFormat.Csv, to: new DateTime(2027, 3, 1, 6, 0, 0))));

        await With(s => s.ScheduleAsync(new ScheduleRequest("sales", "0 8 * * *", ["a@example.com"])));
        for (var day = 0; day < 2; day++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            await Tick();
            await _queue.RunDueAsync(_services);
        }
        var schedule = Assert.Single(await With(s => s.SchedulesAsync()));
        Assert.False(schedule.Enabled);
        Assert.Equal(2, schedule.Failures);
        Assert.Equal("Exceptions.Report.TooLarge", schedule.LastError);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task An_owner_without_access_is_switched_off()
    {
        await With(s => s.ScheduleAsync(new ScheduleRequest("sales", "0 8 * * *", ["a@example.com"])));
        await using (var scope = _services.CreateAsyncScope())
        {
            var handler = ActivatorUtilities.CreateInstance<ReportDeliveryHandler<ReportContextDb>>(scope.ServiceProvider, new Revoked());
            var schedule = Assert.Single(await scope.ServiceProvider.GetRequiredService<IReportService>().SchedulesAsync());
            await handler.ExecuteAsync(new ReportDeliveryJob { ScheduleId = schedule.Id, To = _clock.GetUtcNow().UtcDateTime }, CancellationToken.None);
        }
        Assert.False(Assert.Single(await With(s => s.SchedulesAsync())).Enabled);
        Assert.Empty(_mail.Sent);
    }
}
