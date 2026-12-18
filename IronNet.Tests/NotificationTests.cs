using System.Text.Json;
using IronNet.Notifications;
using IronNet.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests;

public sealed class NotifyContext(DbContextOptions<NotifyContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetNotifications();
}

public class NotificationTests
{
    private sealed class Recipients : INotificationRecipientResolver
    {
        public Task<NotificationRecipient?> ResolveAsync(string userId, CancellationToken cancellationToken)
            => Task.FromResult<NotificationRecipient?>(userId == "ghost" ? null : new NotificationRecipient { UserId = userId, Email = $"{userId}@example.com", Language = "tr" });
    }

    private sealed class Realtime : INotificationRealtime
    {
        public readonly List<string> Events = [];
        public Task NotifyAsync(string userId, NotificationItem item, int unreadCount, CancellationToken cancellationToken)
        {
            lock (Events) Events.Add($"{userId}:{item.Title}:{unreadCount}");
            return Task.CompletedTask;
        }
        public Task UnreadChangedAsync(string userId, int unreadCount, CancellationToken cancellationToken)
        {
            lock (Events) Events.Add($"{userId}:unread:{unreadCount}");
            return Task.CompletedTask;
        }
    }

    private sealed class FlakySms : INotificationChannel
    {
        public int Calls;
        public NotificationChannels Channel => NotificationChannels.Sms;
        public Task DeliverAsync(NotificationMessage message, NotificationRecipient recipient, CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("gateway down");
        }
    }

    private static (ServiceProvider Provider, TestMailbox Mail, Realtime Realtime, TestJobQueue? Jobs, SqliteConnection Db) Build(bool queue, bool sqlite = false)
    {
        var services = new ServiceCollection();
        var mail = new TestMailbox();
        var realtime = new Realtime();
        var jobs = queue ? new TestJobQueue(TimeProvider.System) : null;
        var db = new SqliteConnection("DataSource=:memory:");
        services.AddLogging();
        services.AddSingleton<IronNet.Core.Interfaces.IMailService>(mail);
        services.AddSingleton<IronNet.Core.Interfaces.ITemplatedMailService>(mail);
        services.AddSingleton<INotificationRealtime>(realtime);
        if (jobs is not null) services.AddSingleton<IronNet.Core.Jobs.IBackgroundJobQueue>(jobs);
        if (sqlite)
        {
            db.Open();
            services.AddDbContext<NotifyContext>(o => o.UseSqlite(db));
        }
        services.AddIronNetNotifications(null, n =>
        {
            n.AddEmail().UseRecipients<Recipients>();
            if (sqlite) n.UseEntityFramework<NotifyContext>();
        });
        var provider = services.BuildServiceProvider();
        if (sqlite)
        {
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<NotifyContext>().Database.EnsureCreated();
        }
        return (provider, mail, realtime, jobs, db);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_app_notifications_page_mark_read_and_stay_private(bool sqlite)
    {
        var (provider, _, realtime, _, db) = Build(queue: false, sqlite);
        await using var _p = provider;
        await using var _d = db;
        using var scope = provider.CreateScope();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();

        for (int i = 1; i <= 5; i++)
        {
            await notifications.SendAsync(new NotificationMessage { Type = "order.shipped", Title = $"Order {i}", Data = { ["orderId"] = i.ToString() } }, ["u1"]);
            await Task.Delay(2);
        }
        await notifications.SendAsync(new NotificationMessage { Type = "order.shipped", Title = "Other" }, ["u2"]);

        var page = await notifications.ListAsync("u1", take: 2);
        Assert.Equal(["Order 5", "Order 4"], page.Items.Select(i => i.Title));
        Assert.Equal("5", page.Items[0].Data["orderId"]);
        Assert.True(page.HasMore);
        Assert.Equal(5, page.UnreadCount);

        var next = await notifications.ListAsync("u1", take: 10, before: page.Items[^1].Id);
        Assert.Equal(["Order 3", "Order 2", "Order 1"], next.Items.Select(i => i.Title));
        Assert.False(next.HasMore);

        // Another user's id is ignored.
        var foreign = (await notifications.ListAsync("u2")).Items[0].Id;
        Assert.Equal(1, await notifications.MarkReadAsync("u1", [page.Items[0].Id, foreign]));
        Assert.Equal(1, await notifications.UnreadCountAsync("u2"));
        Assert.Equal(0, await notifications.DeleteAsync("u1", [foreign]));

        Assert.Equal(4, await notifications.MarkAllReadAsync("u1"));
        Assert.Empty((await notifications.ListAsync("u1", unreadOnly: true)).Items);
        Assert.Contains("u1:Order 5:5", realtime.Events);
        Assert.Equal("u1:unread:0", realtime.Events.Last(e => e.StartsWith("u1:")));
    }

    [Fact]
    public async Task Preferences_turn_channels_off_except_for_mandatory_messages()
    {
        var (provider, mail, _, _, db) = Build(queue: false);
        await using var _p = provider;
        await using var _d = db;
        using var scope = provider.CreateScope();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();

        await notifications.SetPreferenceAsync("u1", "marketing", NotificationChannels.Email | NotificationChannels.InApp);
        await notifications.SetPreferenceAsync("u1", "*", NotificationChannels.Sms);

        var both = NotificationChannels.InApp | NotificationChannels.Email;
        await notifications.SendAsync(new NotificationMessage { Type = "marketing", Title = "Sale", Channels = both }, ["u1", "u2"]);
        await notifications.SendAsync(new NotificationMessage { Type = "security.login", Title = "New login", Channels = both, Mandatory = true }, ["u1"]);

        Assert.Equal(["New login"], (await notifications.ListAsync("u1")).Items.Select(i => i.Title));
        Assert.Equal(["u2@example.com", "u1@example.com"], mail.Sent.Select(m => m.To[0]));
        Assert.Equal(2, (await notifications.GetPreferencesAsync("u1")).Count);

        await notifications.SetPreferenceAsync("u1", "marketing", NotificationChannels.None);
        Assert.Single(await notifications.GetPreferencesAsync("u1"));
    }

    [Fact]
    public async Task External_channels_go_through_the_job_queue_and_templates()
    {
        var (provider, mail, _, jobs, db) = Build(queue: true);
        await using var _p = provider;
        await using var _d = db;
        using var scope = provider.CreateScope();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();

        await notifications.SendAsync(new NotificationMessage
        {
            Type = "invoice", Title = "Invoice ready", Link = "https://shop.example/invoices/7",
            Channels = NotificationChannels.Email, EmailTemplate = "Invoice"
        }, ["u1", "ghost"]);

        Assert.Empty(mail.SentTemplates);
        var queued = jobs!.Of<NotificationDeliveryJob>().ToList();
        Assert.Equal(2, queued.Count);

        // The payload survives the JSON round trip of persistent queues.
        var job = JsonSerializer.Deserialize<NotificationDeliveryJob>(JsonSerializer.Serialize(queued[0]))!;
        var handler = scope.ServiceProvider.GetRequiredService<IronNet.Core.Jobs.IBackgroundJobHandler<NotificationDeliveryJob>>();
        await handler.ExecuteAsync(job, default);
        await handler.ExecuteAsync(queued[1], default);

        var sent = Assert.Single(mail.SentTemplates);
        Assert.Equal(("Invoice", "tr", "u1@example.com"), (sent.Template, sent.Language, sent.To[0]));
        Assert.Empty((await notifications.ListAsync("u1")).Items);
    }

    [Fact]
    public async Task A_failing_channel_does_not_stop_the_others_and_fails_the_job_for_a_retry()
    {
        var sms = new FlakySms();
        var services = new ServiceCollection();
        var mail = new TestMailbox();
        services.AddLogging();
        services.AddSingleton<IronNet.Core.Interfaces.IMailService>(mail);
        services.AddSingleton(sms);
        services.AddIronNetNotifications(null, n => n.AddEmail().UseRecipients<Recipients>());
        services.AddScoped<INotificationChannel>(sp => sp.GetRequiredService<FlakySms>());
        await using var provider = services.BuildServiceProvider();
        var delivery = provider.CreateScope().ServiceProvider.GetRequiredService<NotificationDelivery>();

        var message = new NotificationMessage { Type = "t", Title = "<b>Hi</b>", Link = "javascript:alert(1)" };
        await Assert.ThrowsAsync<AggregateException>(() => delivery.DeliverAsync("u1", NotificationChannels.Email | NotificationChannels.Sms, message, default));

        Assert.Equal(1, sms.Calls);
        var sent = Assert.Single(mail.Sent);
        Assert.Contains("&lt;b&gt;Hi&lt;/b&gt;", sent.Body);
        Assert.DoesNotContain("javascript", sent.Body);
    }

    [Fact]
    public async Task SignalR_registration_resolves_the_hub_publisher_and_user_claim()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIronNetNotifications(null, n => n.UseSignalR());
        await using var provider = services.BuildServiceProvider();

        Assert.IsType<SignalRNotificationRealtime>(provider.GetRequiredService<INotificationRealtime>());
        Assert.IsType<NotificationUserIdProvider>(provider.GetRequiredService<Microsoft.AspNetCore.SignalR.IUserIdProvider>());
        Assert.NotNull(provider.CreateScope().ServiceProvider.GetRequiredService<INotificationService>());
    }
}
