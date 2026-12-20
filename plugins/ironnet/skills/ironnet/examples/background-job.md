# Background jobs: work after the request, and every night

Anything slow or unreliable (mail, a provider's API, a report) runs as a job: the request answers at
once, the job is retried with backoff and dead-lettered after `MaxAttempts` (5). API in
`references/messaging.md` → Background jobs.

## Setup (once)

```csharp
// {Ns}/Program.cs
builder.Services.AddIronNetBackgroundJobs(builder.Configuration, jobs => jobs
    .UseEntityFramework<ApplicationDbContext>()
    .AddHandlersFromAssembly(typeof({Ns}.Business.DependencyInjection).Assembly)
    .AddRecurring<CleanupExpiredInvitations>("cleanup-expired-invitations", "0 3 * * *",
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")));

// {Ns}.Infrastructure/Persistence/ApplicationDbContext.cs → OnModelCreating
modelBuilder.ApplyIronNetBackgroundJobs();
```

Then a migration (`AddBackgroundJobs`). Several API instances can share the table: each job and each
recurring occurrence runs once.

## A job queued by a command

```csharp
// Business/Features/Invitations/Jobs/SendInvitationMail.cs
// Ids only: the job reads fresh data when it runs, and the payload is stored as JSON.
public record SendInvitationMail(Guid InvitationId) : IBackgroundJob;

public class SendInvitationMailHandler(IInvitationRepository invitations, IUnitOfWork unitOfWork, ITemplatedMailService mail)
    : IBackgroundJobHandler<SendInvitationMail>
{
    public async Task ExecuteAsync(SendInvitationMail job, CancellationToken cancellationToken)
    {
        Invitation? invitation = await invitations.GetByIdAsync(job.InvitationId, cancellationToken: cancellationToken);
        // Deleted or already sent: a job can run again after a crash, so finish quietly.
        if (invitation is null || invitation.SentAt is not null) return;

        await mail.SendAsync(new TemplatedMail { /* template "Invitation", invitation.Email, model, language */ }, cancellationToken);
        invitation.SentAt = DateTime.UtcNow;
        await invitations.UpdateAsync(invitation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);   // no transaction behavior outside requests
    }
}
```

```csharp
// In CreateInvitationHandler, after AddAsync
await jobs.EnqueueAsync(new SendInvitationMail(invitation.Id), cancellationToken);
```

- **Job handlers are not requests**: no pipeline, no transaction behavior, no current user. A job
  handler that changes data saves it itself with `IUnitOfWork.SaveChangesAsync`
  (`BulkSoftDeleteAsync` / `BulkDeleteAsync` run at once). Permission checks happen in the command that queues the job.
- **Idempotent**: handlers may run twice after a crash. Check a state (`SentAt`) before acting, or
  use a provider's idempotency key.
- **Tenants**: in a multi-tenant app, put the tenant id in the job and call
  `tenantContext.Use(job.TenantId)` first; jobs have no request to take it from.
- Later: `ScheduleAsync(job, TimeSpan.FromHours(24))` (a reminder the next day).
- When the job must start only after the command's data is committed and other services must react,
  use a domain event with the outbox (`references/data.md`) instead of a job.

## A recurring job

```csharp
public record CleanupExpiredInvitations : IBackgroundJob;

public class CleanupExpiredInvitationsHandler(IInvitationRepository invitations, TimeProvider clock)
    : IBackgroundJobHandler<CleanupExpiredInvitations>
{
    public async Task ExecuteAsync(CleanupExpiredInvitations job, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;   // TimeProvider: tests move the clock
        await invitations.BulkSoftDeleteAsync(x => x.ExpiresAt < now && x.AcceptedAt == null, cancellationToken);
    }
}
```

Five-field cron with a time zone; one run per occurrence across instances.

## Testing

```csharp
host.User.SignIn(TestUser.NewId(), permissions: ["Invitations.Create"]);
await host.SendAsync(new CreateInvitationCommand { Email = "a@example.com" });

Assert.Single(host.Jobs.Of<SendInvitationMail>());
await host.RunDueJobsAsync();                 // runs the handler with the registered services
Assert.Single(host.Mail.SentTemplates);
```

On Hangfire (`AddIronNetHangfireJobs`) the jobs and handlers stay the same; Hangfire stores and
retries them and shows its dashboard. Protect that dashboard; it is not behind IronNet's pipeline.
