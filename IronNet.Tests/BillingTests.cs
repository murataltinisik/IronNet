using System.Security.Cryptography;
using System.Text;
using IronNet.Behaviors;
using IronNet.Core.Attributes;
using IronNet.Core.Billing;
using IronNet.Data.Billing;
using IronNet.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class BillingDb(DbContextOptions<BillingDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetBilling();
}

public class BillingTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Owner : ISubscriptionOwner
    {
        public string? OwnerId { get; set; } = "acme";
    }

    private sealed class Seats : IUsageCounter
    {
        public long Count { get; set; }
        public string Metric => "Users";
        public Task<long> CountAsync(string ownerId, CancellationToken cancellationToken = default) => Task.FromResult(Count);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly Microsoft.Data.Sqlite.SqliteConnection? _sqlite;
        public Clock Clock { get; } = new();
        public Owner Owner { get; } = new();
        public Seats Seats { get; } = new();

        public Fixture(bool sqlite = false)
        {
            var services = new ServiceCollection();
            if (sqlite)
            {
                _sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
                _sqlite.Open();
                services.AddDbContext<BillingDb>(o => o.UseSqlite(_sqlite));
            }
            else
            {
                string db = Guid.NewGuid().ToString();
                services.AddDbContext<BillingDb>(o => o.UseInMemoryDatabase(db));
            }
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ISubscriptionOwner>(Owner);
            services.AddSingleton<IUsageCounter>(Seats);
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddIronNetBilling<BillingDb>(null);
            services.Configure<BillingOptions>(o =>
            {
                o.Plans["free"] = new PlanDefinition { Limits = { ["Invoices"] = 3, ["Users"] = 1 } };
                o.Plans["pro"] = new PlanDefinition
                {
                    Price = 499, TrialDays = 14, Features = ["Exports"], StripePriceId = "price_pro",
                    Limits = { ["Invoices"] = -1, ["Users"] = 10, ["Exports"] = 2 }
                };
                o.Plans["yearly"] = new PlanDefinition { Price = 4990, Interval = BillingInterval.Year, Limits = { ["Invoices"] = 100 } };
            });
            services.AddIronNetPayments().AddSubscriptions();
            services.AddKeyedSingleton<ISubscriptionGateway>("stripe", (_, _) => new StripeSubscriptionGateway(new StripeGateway(new HttpClient(),
                Options.Create(new StripeOptions { SecretKey = "sk_test", WebhookSecret = WebhookSecret }), clock: Clock)));
            _services = services.BuildServiceProvider();
            if (sqlite)
            {
                using var scope = _services.CreateScope();
                scope.ServiceProvider.GetRequiredService<BillingDb>().Database.EnsureCreated();
            }
        }

        public async Task<T> In<T>(Func<IServiceProvider, Task<T>> work, bool save = true)
        {
            await using var scope = _services.CreateAsyncScope();
            var result = await work(scope.ServiceProvider);
            if (save) await scope.ServiceProvider.GetRequiredService<BillingDb>().SaveChangesAsync();
            return result;
        }

        public Task<SubscriptionState> State() => In(sp => sp.GetRequiredService<ISubscriptions>().CurrentAsync());

        public Task<bool> TryUse(string metric, long amount = 1) => In(sp => sp.GetRequiredService<IQuotas>().TryConsumeAsync(metric, amount));

        public Task<int> Maintain() => _services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .OfType<SubscriptionMaintenanceService<BillingDb>>().Single().RunOnceAsync(CancellationToken.None);

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            _sqlite?.Dispose();
        }
    }

    private const string WebhookSecret = "whsec_test";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Default_plan_limits_reset_every_month(bool sqlite)
    {
        await using var f = new Fixture(sqlite);
        var state = await f.State();
        Assert.True(state.IsDefault);
        Assert.Equal("free", state.Plan.Code);

        Assert.True(await f.TryUse("Invoices", 2));
        Assert.True(await f.TryUse("Invoices"));
        Assert.False(await f.TryUse("Invoices"));
        Assert.False(await f.TryUse("Exports"));      // not in the plan

        var ex = await Assert.ThrowsAsync<QuotaExceededException>(() => f.In(async sp =>
        {
            await sp.GetRequiredService<IQuotas>().ConsumeAsync("Invoices");
            return 0;
        }));
        Assert.Equal(402, ex.StatusCode);
        Assert.Equal(3, ex.Limit);
        Assert.Equal(3, ex.Used);

        await f.In(async sp => { await sp.GetRequiredService<IQuotas>().ReleaseAsync("Invoices"); return 0; });
        Assert.True(await f.TryUse("Invoices"));

        f.Clock.Now = f.Clock.Now.AddMonths(1);
        Assert.Equal(0, (await f.In(sp => sp.GetRequiredService<IQuotas>().UsageAsync("Invoices"))).Used);
        Assert.True(await f.TryUse("Invoices", 3));
    }

    [Fact]
    public async Task Uses_in_one_unit_of_work_add_up()
    {
        await using var f = new Fixture(sqlite: true);
        bool fourth = await f.In(async sp =>
        {
            var quotas = sp.GetRequiredService<IQuotas>();
            for (int i = 0; i < 3; i++) Assert.True(await quotas.TryConsumeAsync("Invoices"));
            return await quotas.TryConsumeAsync("Invoices");
        });
        Assert.False(fourth);
        // A failed unit of work (not saved) uses nothing.
        await f.In(sp => sp.GetRequiredService<IQuotas>().TryConsumeAsync("Invoices"), save: false);
        Assert.Equal(3, (await f.In(sp => sp.GetRequiredService<IQuotas>().UsageAsync("Invoices"))).Used);
    }

    [Fact]
    public async Task Counted_metrics_check_the_live_count()
    {
        await using var f = new Fixture();
        f.Seats.Count = 0;
        Assert.True(await f.TryUse("Users"));
        f.Seats.Count = 1;
        Assert.False(await f.TryUse("Users"));
    }

    [Fact]
    public async Task Trial_past_due_grace_and_renewal()
    {
        await using var f = new Fixture();
        await f.In(sp => sp.GetRequiredService<ISubscriptions>().StartAsync("acme", "pro"));
        var trial = await f.State();
        Assert.Equal(SubscriptionStatus.Trialing, trial.Status);
        Assert.True(await f.In(sp => sp.GetRequiredService<IQuotas>().HasFeatureAsync("Exports")));
        Assert.True(await f.TryUse("Invoices", 1000));   // unlimited

        f.Clock.Now = f.Clock.Now.AddDays(15);
        Assert.Equal(SubscriptionStatus.PastDue, (await f.State()).Status);
        Assert.Equal(1, await f.Maintain());

        f.Clock.Now = f.Clock.Now.AddDays(3);
        var expired = await f.State();
        Assert.True(expired.IsDefault);
        Assert.Equal("free", expired.Plan.Code);
        await f.Maintain();

        // The trial is given once.
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.In(sp => sp.GetRequiredService<ISubscriptions>().ChangePlanAsync("acme", "pro"), save: false));

        var paid = await f.In(sp => sp.GetRequiredService<ISubscriptions>().StartAsync("acme", "pro", paid: true));
        Assert.Equal(SubscriptionStatus.Active, paid.Status);
        Assert.Equal(f.Clock.Now.UtcDateTime.AddMonths(1), paid.PeriodEnd);

        f.Clock.Now = f.Clock.Now.AddMonths(1).AddHours(1);
        var renewed = await f.In(sp => sp.GetRequiredService<ISubscriptions>().RenewAsync("acme"));
        Assert.Equal(SubscriptionStatus.Active, renewed.Status);
        Assert.Equal(paid.PeriodEnd, renewed.PeriodStart);
        Assert.Equal(paid.PeriodEnd.AddMonths(1), renewed.PeriodEnd);
    }

    [Fact]
    public async Task Cancel_keeps_the_period_and_downgrades_wait_for_its_end()
    {
        await using var f = new Fixture();
        var start = await f.In(sp => sp.GetRequiredService<ISubscriptions>().StartAsync("acme", "pro", paid: true));
        var pending = await f.In(sp => sp.GetRequiredService<ISubscriptions>().ChangePlanAsync("acme", "yearly", atPeriodEnd: true));
        Assert.Equal("pro", pending.Plan.Code);
        Assert.Equal("yearly", pending.PendingPlanCode);

        f.Clock.Now = start.PeriodEnd.AddMinutes(5);
        var renewed = await f.In(sp => sp.GetRequiredService<ISubscriptions>().RenewAsync("acme"));
        Assert.Equal("yearly", renewed.Plan.Code);
        Assert.Equal(start.PeriodEnd.AddYears(1), renewed.PeriodEnd);
        // Yearly plans still count usage per month.
        Assert.Equal(start.PeriodEnd.AddMonths(0), QuotaService<BillingDb>.UsagePeriod(renewed.PeriodStart, f.Clock.Now.UtcDateTime));

        var cancelling = await f.In(sp => sp.GetRequiredService<ISubscriptions>().CancelAsync("acme"));
        Assert.Equal(SubscriptionStatus.Cancelling, cancelling.Status);
        Assert.Equal("yearly", cancelling.Plan.Code);
        f.Clock.Now = renewed.PeriodEnd.AddSeconds(1);
        Assert.True((await f.State()).IsDefault);
    }

    private sealed record ExportQuery : IRequest<int>;

    [RequiresPlanFeature("Exports")]
    [ConsumesQuota("Exports")]
    private sealed record PlanExportQuery : IRequest<int>;

    [Fact]
    public async Task Pipeline_attributes_answer_402()
    {
        await using var f = new Fixture();
        var feature = await Assert.ThrowsAsync<PlanFeatureRequiredException>(() => f.In(sp =>
            new PlanFeatureBehavior<PlanExportQuery, int>(sp.GetRequiredService<IQuotas>()).Handle(new PlanExportQuery(), _ => Task.FromResult(1), default)));
        Assert.Equal(402, feature.StatusCode);
        Assert.Equal("Exports", feature.Feature);

        await f.In(sp => sp.GetRequiredService<ISubscriptions>().StartAsync("acme", "pro", paid: true));
        async Task<int> Run() => await f.In(sp =>
        {
            var quotas = sp.GetRequiredService<IQuotas>();
            return new PlanFeatureBehavior<PlanExportQuery, int>(quotas).Handle(new PlanExportQuery(),
                ct => new QuotaBehavior<PlanExportQuery, int>(quotas).Handle(new PlanExportQuery(), _ => Task.FromResult(1), ct), default);
        });
        Assert.Equal(1, await Run());
        Assert.Equal(1, await Run());
        await Assert.ThrowsAsync<QuotaExceededException>(Run);

        // Requests without the attributes pass untouched, also without billing.
        Assert.Equal(7, await new QuotaBehavior<ExportQuery, int>().Handle(new ExportQuery(), _ => Task.FromResult(7), default));
    }

    private static PaymentCallback Signed(Clock clock, string body)
    {
        string t = clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        string v1 = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(WebhookSecret), Encoding.UTF8.GetBytes($"{t}.{body}")));
        return new PaymentCallback
        {
            Body = body,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Stripe-Signature"] = $"t={t},v1={v1}" }
        };
    }

    [Fact]
    public async Task Stripe_webhooks_start_renew_fail_and_cancel()
    {
        await using var f = new Fixture();
        long end = f.Clock.Now.AddMonths(1).ToUnixTimeSeconds();
        Task<SubscriptionEvent> Hook(string body) => f.In(sp => sp.GetRequiredService<SubscriptionPayments>().HandleAsync("stripe", Signed(f.Clock, body)));

        // invoice.paid can arrive before checkout.session.completed.
        var first = await Hook("""{"type":"invoice.paid","data":{"object":{"parent":{"subscription_details":{"subscription":"sub_1","metadata":{"owner":"acme","plan":"pro"}}},"lines":{"data":[{"period":{"end":""" + end + "}}]}}}}");
        Assert.Equal(SubscriptionEventKind.Renewed, first.Kind);
        var state = await f.State();
        Assert.Equal(SubscriptionStatus.Active, state.Status);
        Assert.Equal("pro", state.Plan.Code);
        Assert.Equal("sub_1", state.ExternalId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(end).UtcDateTime, state.PeriodEnd);

        await Hook("""{"type":"checkout.session.completed","data":{"object":{"mode":"subscription","subscription":"sub_1","client_reference_id":"acme","metadata":{"plan":"pro"}}}}""");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(end).UtcDateTime, (await f.State()).PeriodEnd);   // repeated: no extra period

        await Hook("""{"type":"invoice.payment_failed","data":{"object":{"subscription":"sub_1"}}}""");
        Assert.Equal(SubscriptionStatus.PastDue, (await f.State()).Status);

        await Hook("""{"type":"customer.subscription.deleted","data":{"object":{"id":"sub_1"}}}""");
        Assert.Equal(SubscriptionStatus.Cancelling, (await f.State()).Status);

        var forged = Signed(f.Clock, "{}") ;
        await Assert.ThrowsAsync<PaymentCallbackException>(() => f.In(sp => sp.GetRequiredService<SubscriptionPayments>()
            .HandleAsync("stripe", new PaymentCallback { Body = """{"type":"invoice.paid"}""", Headers = forged.Headers })));
    }
}
