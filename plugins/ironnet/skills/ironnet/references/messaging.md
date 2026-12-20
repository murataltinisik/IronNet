<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Jobs, mail, notifications, SMS/push, webhooks, reports

## Background jobs

```csharp
public record SendInvoice(Guid OrderId) : IBackgroundJob;

public class SendInvoiceHandler(IMailService mail) : IBackgroundJobHandler<SendInvoice>
{
    public Task ExecuteAsync(SendInvoice job, CancellationToken ct) => ...;
}

await _jobs.EnqueueAsync(new SendInvoice(order.Id));                  // as soon as possible
await _jobs.ScheduleAsync(new SendInvoice(order.Id), TimeSpan.FromHours(1));

builder.Services.AddIronNetBackgroundJobs(builder.Configuration, jobs => jobs
    .UseEntityFramework<AppDbContext>()                                 // modelBuilder.ApplyIronNetBackgroundJobs()
    .AddHandlersFromAssembly(typeof(Program).Assembly)
    .AddRecurring<NightlyCleanup>("nightly-cleanup", "0 3 * * *",
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")));
```

Jobs are stored before `EnqueueAsync` returns, run in their own DI scope, are retried with
exponential backoff and dead-lettered after `MaxAttempts`. Several API instances can share the
EF store: each job and each recurring occurrence runs once. Handlers may still run twice after a
crash, so keep them idempotent.

### On Hangfire

```csharp
builder.Services.AddHangfire(c => c.UseSqlServerStorage(connectionString));
builder.Services.AddHangfireServer();
builder.Services.AddIronNetHangfireJobs(jobs => jobs
    .AddHandlersFromAssembly(typeof(Program).Assembly)
    .AddRecurring<CleanupJob>("cleanup", "0 3 * * *"));
```

Handlers and `IBackgroundJobQueue` stay the same; Hangfire stores the jobs, retries them and shows them on its dashboard.

## Mail templates

```text
Templates/Mail/
  en/_layout.html          <html>…<title>{{ subject }}</title>…{{{ body }}}…</html>
  en/PasswordReset.html    Subject: Reset your password, {{ Name }}
                           <p>Hello {{ Name }}, <a href="{{ Link }}">reset it</a>.</p>
  tr/PasswordReset.html
```

```csharp
builder.Services.AddIronNetMailTemplates(builder.Configuration);

await _mail.QueueAsync(new TemplatedMail
{
    To = [user.Email], Template = "PasswordReset", Language = user.Language,
    Model = new { user.Name, Link = resetUrl }
});
```

Values are HTML-encoded (`{{{ }}}` writes trusted HTML as is); templates cannot run code.
`App.X` reads `MailTemplates:Globals`. `QueueAsync` needs `AddIronNetBackgroundJobs`.

## Notifications

```csharp
services.AddIronNetNotifications(configuration, n => n
    .UseEntityFramework<AppDbContext>()      // modelBuilder.ApplyIronNetNotifications()
    .UseSignalR()                            // app.MapIronNetNotifications("/hubs/notifications")
    .AddEmail()                              // IMailService, or EmailTemplate via ITemplatedMailService
    .UseRecipients<UserRecipients>());       // INotificationRecipientResolver: e-mail, phone, push tokens, language

await _notifications.SendAsync(new NotificationMessage
{
    Type = "order.shipped",
    Title = _localization.Translate("Notifications.OrderShipped"),
    Link = $"/orders/{order.Id}",
    Data = { ["orderId"] = order.Id.ToString() },
    Channels = NotificationChannels.InApp | NotificationChannels.Email
}, [order.CustomerId]);
```

The in-app notification is stored and pushed to the user's open clients (`notification` with the
item and unread count, `unread` when the count changes elsewhere). E-mail, SMS and push go through
the background job queue when one is registered, so they are retried and do not slow the request.
`ListAsync(userId, unreadOnly, take, before)` pages newest first; `MarkReadAsync`, `MarkAllReadAsync`
and `DeleteAsync` only touch the user's own notifications. Users turn channels off per type
(`SetPreferenceAsync(userId, "marketing", NotificationChannels.Email)`, `"*"` for every type);
`Mandatory = true` messages ignore that. `PurgeAsync(TimeSpan.FromDays(90))` fits a recurring job.

The hub requires an authenticated connection. Browsers cannot send headers to WebSockets, so let
JwtBearer read the token from the query string for the hub path:

```csharp
options.Events = new JwtBearerEvents
{
    OnMessageReceived = ctx =>
    {
        if (ctx.HttpContext.Request.Path.StartsWithSegments("/hubs/notifications"))
            ctx.Token = ctx.Request.Query["access_token"];
        return Task.CompletedTask;
    }
};
```

## SMS and push

```csharp
services.AddIronNetNetgsm(configuration);        // or AddIronNetIletiMerkezi / AddIronNetTwilio -> ISmsSender
services.AddIronNetFcm(configuration);           // IPushSender, service account JSON or file

await _sms.SendAsync(new SmsMessage("0532 123 45 67", "Doğrulama kodunuz: 482913"));
var result = await _push.SendAsync(new PushMessage { Tokens = tokens, Title = "Kargoda", Data = { ... } });
// result.InvalidTokens: uninstalled apps, remove them

services.AddIronNetNotifications(configuration, n => n.AddSms().AddPush());   // as notification channels
```

Numbers are normalized (`PhoneNumbers.ToE164`, `ToNational`; Turkish numbers by default). A refused
message throws `MessagingException`, so queued notifications are retried. With
`PushNotificationChannel`, register an `IPushTokenCleanup` to delete dead tokens. `IronNetTestHost`
records messages in `host.Sms` and `host.Push`.

| Section (`IronNet:Services:…`) | Keys |
|---|---|
| `Sms:Netgsm` | `UserCode`, `Password`, `Header`, `IysFilter` |
| `Sms:IletiMerkezi` | `ApiKey`, `ApiSecret`, `Sender`, `Iys`, `IysList` |
| `Sms:Twilio` | `AccountSid`, `AuthToken`, `From` or `MessagingServiceSid` |
| `Push:Fcm` | `ServiceAccountJson` or `ServiceAccountFile`, `Concurrency` |

## Webhooks

```csharp
builder.Services.AddIronNetWebhooks(builder.Configuration);

await _webhooks.QueueAsync(endpoint.Url, endpoint.Secret, "order.paid", new { order.Id, order.Total });

// receiving
app.MapPost("/hooks/payments", Handle).RequireWebhookSignature("Webhooks:Payments:Secret");
[VerifyWebhookSignature("Webhooks:Payments:Secret")] public IActionResult Receive(...) { ... }
```

Receivers check `X-Webhook-Signature` = `t={unix},v1=hex(HMAC-SHA256(secret, "{t}.{body}"))` and
should ignore a repeated `X-Webhook-Id`. Deliveries only go to public https addresses.

## Scheduled reports

```csharp
public sealed class SalesReport(AppDbContext db) : Report<SaleRow>   // a singleton: use IDbContextFactory for EF
{
    public override string Name => "sales";            // title: language key "Reports.sales"
    public override string? Permission => "Reports.Sales";

    public override IAsyncEnumerable<SaleRow> RowsAsync(ReportContext context, CancellationToken ct) => ...;
}

builder.Services.AddIronNetReports<AppDbContext>(builder.Configuration, typeof(Program).Assembly);
// OnModelCreating: modelBuilder.ApplyIronNetReports();   needs IronNet.BackgroundJobs, DataExchange and mail
```

`IReportService` runs a report for the current user (`RunAsync` → CSV or xlsx file) and manages their
subscriptions: `ScheduleAsync(new ScheduleRequest("sales", "0 8 * * 1", ["boss@example.com"], DataFormat.Xlsx,
"Europe/Istanbul"))`, `SchedulesAsync`, `SetEnabledAsync`, `DeleteAsync` (only their own; others' are 404).
A scheduler queues a `ReportDeliveryJob` for every due subscription (one per occurrence, also with several
instances); the job builds the file in the subscriber's language and mails it. `ReportContext.From` is the
previous delivery, so a weekly report covers the week since the last one.

Guard rails: rows (`MaxRows`) and attachment size limits, schedules more often than `MinimumIntervalMinutes`
(60) refused, at most `MaxRecipients` plain addresses, `AllowedRecipientDomains` so company data does not go to
private mailboxes, a subscription switched off after `DisableAfterFailures` failures in a row. Register an
`IReportAccess` to check before each delivery that the owner still may see the data (otherwise the permission is
checked when subscribing). Language keys: `Exceptions.Report.NotFound / InvalidSchedule / InvalidRecipient /
TooManySchedules / TooLarge`, `Reports.Mail.Subject` ({0} title, {1} date), `Reports.Mail.Body` ({0} title, {1} period).
