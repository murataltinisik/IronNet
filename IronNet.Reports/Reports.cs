using System.Net;
using System.Net.Mail;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IronNet.BackgroundJobs;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Mail;
using IronNet.Core.Options;
using IronNet.DataExchange;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Reports;

/// <summary>What a report run gets: who it is for, the period it covers and its parameters.</summary>
/// <param name="UserId">The user who runs it or owns the subscription.</param>
/// <param name="From">The previous delivery of a subscription (or the requested start); null when unbounded.</param>
/// <param name="To">The time of this run (or the requested end).</param>
/// <param name="Parameters">Values chosen by the user ("region" → "ege").</param>
public sealed record ReportContext(string? UserId, DateTime? From, DateTime To, IReadOnlyDictionary<string, string> Parameters);

/// <summary>Use <see cref="Report{TRow}"/>; this base only lets the service run any report.</summary>
public abstract class Report
{
    /// <summary>Stable id used in URLs and subscriptions ("sales-daily"); the title is the language key "Reports.{Name}".</summary>
    public abstract string Name { get; }

    /// <summary>Needed to run or subscribe; checked again before every scheduled delivery.</summary>
    public virtual string? Permission => null;

    internal abstract Task<int> WriteAsync(IDataExporter exporter, ReportContext context, DataFormat format, Stream output, int maxRows, CancellationToken cancellationToken);
}

/// <summary>
/// A report: rows of <typeparamref name="TRow"/> (columns from its properties,
/// [ExchangeColumn] for headers and formats, as in IronNet.DataExchange).
/// </summary>
public abstract class Report<TRow> : Report
{
    /// <summary>The rows; stream them from the database (AsAsyncEnumerable) instead of loading a list.</summary>
    public abstract IAsyncEnumerable<TRow> RowsAsync(ReportContext context, CancellationToken cancellationToken);

    internal override async Task<int> WriteAsync(IDataExporter exporter, ReportContext context, DataFormat format, Stream output, int maxRows, CancellationToken cancellationToken)
    {
        var counter = new RowCounter();
        await exporter.ExportAsync(Limit(RowsAsync(context, cancellationToken), maxRows, counter, cancellationToken), format, output, cancellationToken);
        return counter.Count;
    }

    private sealed class RowCounter { public int Count; }

    private static async IAsyncEnumerable<TRow> Limit(IAsyncEnumerable<TRow> rows, int max, RowCounter counter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var row in rows.WithCancellation(cancellationToken))
        {
            if (++counter.Count > max) throw new ReportTooLargeException();
            yield return row;
        }
    }
}

internal sealed class ReportTooLargeException : Exception;

/// <summary>A user's subscription to a report.</summary>
public class ReportSchedule
{
    public Guid Id { get; set; }
    public string Report { get; set; } = "";
    public string OwnerId { get; set; } = "";
    /// <summary>Comma separated e-mail addresses.</summary>
    public string Recipients { get; set; } = "";
    public string Cron { get; set; } = "";
    public string TimeZone { get; set; } = "UTC";
    public DataFormat Format { get; set; } = DataFormat.Xlsx;
    /// <summary>JSON object of parameters.</summary>
    public string? Parameters { get; set; }
    public string Language { get; set; } = "en";
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime NextRunAt { get; set; }
    public DateTime? LastRunAt { get; set; }
    public string? LastError { get; set; }
    public int Failures { get; set; }

    public IReadOnlyList<string> RecipientList => Recipients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public IReadOnlyDictionary<string, string> ParameterMap
        => string.IsNullOrEmpty(Parameters) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(Parameters) ?? [];
}

public sealed record ScheduleRequest(string Report, string Cron, IReadOnlyList<string> Recipients, DataFormat Format = DataFormat.Xlsx,
    string? TimeZone = null, IReadOnlyDictionary<string, string>? Parameters = null, string? Language = null);

/// <summary>
/// Whether a subscription's owner may still receive a report. Register one that
/// reads the user's current permissions (and that the account is active):
/// without it, the permission is only checked when the user subscribes.
/// </summary>
public interface IReportAccess
{
    Task<bool> CanRunAsync(string userId, Report report, CancellationToken cancellationToken);
}

/// <summary>Bound from "IronNet:Services:Reports".</summary>
public class ReportOptions : IValidatedOptions
{
    public int MaxRows { get; set; } = 100_000;
    public int MaxAttachmentBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxRecipients { get; set; } = 10;
    public int MaxSchedulesPerUser { get; set; } = 20;
    /// <summary>Schedules firing more often are refused (a report every minute is a mail bomb).</summary>
    public int MinimumIntervalMinutes { get; set; } = 60;
    /// <summary>
    /// Recipient domains ("example.com"); empty allows any address. Set it, so a
    /// subscription cannot send company data to a private mailbox.
    /// </summary>
    public List<string> AllowedRecipientDomains { get; set; } = [];
    /// <summary>A subscription that fails this many times in a row is switched off.</summary>
    public int DisableAfterFailures { get; set; } = 5;
    public int PollSeconds { get; set; } = 60;
    /// <summary>Send a mail even when the report has no rows.</summary>
    public bool SendEmpty { get; set; } = true;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Between(MaxRows, 1, 10_000_000, "MaxRows")
        .Between(MaxAttachmentBytes, 1024, 100 * 1024 * 1024, "MaxAttachmentBytes")
        .Between(MaxRecipients, 1, 1000, "MaxRecipients")
        .AtLeast(MaxSchedulesPerUser, 1, "MaxSchedulesPerUser")
        .AtLeast(MinimumIntervalMinutes, 1, "MinimumIntervalMinutes")
        .AtLeast(DisableAfterFailures, 1, "DisableAfterFailures")
        .Between(PollSeconds, 5, 3600, "PollSeconds");
}

public interface IReportService
{
    /// <summary>Reports the current user may run.</summary>
    IReadOnlyList<Report> Available();

    /// <summary>Runs a report now for the current user (a download).</summary>
    Task<ExportFile> RunAsync(string report, DataFormat format, IReadOnlyDictionary<string, string>? parameters = null,
        DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default);

    /// <summary>Subscribes the current user; the first delivery is the next cron occurrence.</summary>
    Task<ReportSchedule> ScheduleAsync(ScheduleRequest request, CancellationToken cancellationToken = default);

    /// <summary>The current user's subscriptions.</summary>
    Task<IReadOnlyList<ReportSchedule>> SchedulesAsync(CancellationToken cancellationToken = default);

    Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class ReportService<TContext>(
    TContext context,
    IEnumerable<Report> reports,
    ICurrentUserService user,
    ILocalizationService localization,
    IDataExporter exporter,
    IOptions<ReportOptions> options,
    TimeProvider clock) : IReportService where TContext : DbContext
{
    public IReadOnlyList<Report> Available() => reports.Where(r => r.Permission is null || user.HasPermission(r.Permission)).ToList();

    public async Task<ExportFile> RunAsync(string report, DataFormat format, IReadOnlyDictionary<string, string>? parameters = null,
        DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
    {
        var definition = Find(report);
        var run = new ReportContext(user.UserId, from, to ?? clock.GetUtcNow().UtcDateTime, parameters ?? new Dictionary<string, string>());
        return (await ReportRunner.RunAsync(definition, run, format, exporter, options.Value, localization, clock, cancellationToken)).File;
    }

    public async Task<ReportSchedule> ScheduleAsync(ScheduleRequest request, CancellationToken cancellationToken = default)
    {
        var definition = Find(request.Report);
        var owner = user.UserId ?? throw new UnauthenticatedException(localization.Translate("Exceptions.User.Unauthenticated"));
        var o = options.Value;

        TimeZoneInfo zone;
        CronExpression cron;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZone ?? "UTC");
            cron = CronExpression.Parse(request.Cron);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new SafeException(localization.Translate("Exceptions.Report.InvalidSchedule"));
        }
        var now = clock.GetUtcNow().UtcDateTime;
        var next = cron.GetNextOccurrence(now, zone);
        if (next is null || ShortestGap(cron, zone, now) < TimeSpan.FromMinutes(o.MinimumIntervalMinutes))
            throw new SafeException(localization.Translate("Exceptions.Report.InvalidSchedule"));

        var recipients = request.Recipients.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (recipients.Count == 0 || recipients.Count > o.MaxRecipients || recipients.Any(r => !Allowed(r, o)))
            throw new SafeException(localization.Translate("Exceptions.Report.InvalidRecipient"));

        if (await context.Set<ReportSchedule>().CountAsync(s => s.OwnerId == owner, cancellationToken) >= o.MaxSchedulesPerUser)
            throw new SafeException(localization.Translate("Exceptions.Report.TooManySchedules"));

        var schedule = new ReportSchedule
        {
            Id = Guid.CreateVersion7(),
            Report = definition.Name,
            OwnerId = owner,
            Recipients = string.Join(",", recipients),
            Cron = cron.Expression,
            TimeZone = zone.Id,
            Format = request.Format,
            Parameters = request.Parameters is { Count: > 0 } p ? JsonSerializer.Serialize(p) : null,
            Language = request.Language ?? localization.CurrentLocale,
            CreatedAt = now,
            NextRunAt = next.Value
        };
        context.Add(schedule);
        await context.SaveChangesAsync(cancellationToken);
        return schedule;
    }

    public async Task<IReadOnlyList<ReportSchedule>> SchedulesAsync(CancellationToken cancellationToken = default)
    {
        var owner = user.UserId;
        if (owner is null) return [];
        return await context.Set<ReportSchedule>().AsNoTracking().Where(s => s.OwnerId == owner).OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken);
    }

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken = default)
    {
        var schedule = await Own(id, cancellationToken);
        schedule.Enabled = enabled;
        if (enabled)
        {
            schedule.Failures = 0;
            // Resume from now, not with every occurrence missed while paused.
            schedule.NextRunAt = CronExpression.Parse(schedule.Cron).GetNextOccurrence(clock.GetUtcNow().UtcDateTime, TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone)) ?? schedule.NextRunAt;
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        context.Remove(await Own(id, cancellationToken));
        await context.SaveChangesAsync(cancellationToken);
    }

    // Someone else's subscription is reported as missing, not as forbidden.
    private async Task<ReportSchedule> Own(Guid id, CancellationToken cancellationToken)
        => await context.Set<ReportSchedule>().FirstOrDefaultAsync(s => s.Id == id && s.OwnerId == user.UserId, cancellationToken)
           ?? throw new NotFoundException(localization.Translate("Exceptions.Report.NotFound"));

    private Report Find(string name)
    {
        var report = reports.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotFoundException(localization.Translate("Exceptions.Report.NotFound"));
        if (report.Permission is not null && !user.HasPermission(report.Permission))
            throw new ForbiddenException(localization.Translate("Exceptions.User.ForbiddenPermission"));
        return report;
    }

    private static bool Allowed(string address, ReportOptions o)
    {
        if (!MailAddress.TryCreate(address, out var mail) || mail.Address != address) return false;
        return o.AllowedRecipientDomains.Count == 0 || o.AllowedRecipientDomains.Any(d => mail.Host.Equals(d, StringComparison.OrdinalIgnoreCase));
    }

    // The smallest gap between the next few occurrences ("*/5 * * * *" → 5 minutes).
    private static TimeSpan ShortestGap(CronExpression cron, TimeZoneInfo zone, DateTime now)
    {
        var shortest = TimeSpan.MaxValue;
        var previous = cron.GetNextOccurrence(now, zone);
        for (var i = 0; i < 50 && previous is { } p; i++)
        {
            var next = cron.GetNextOccurrence(p, zone);
            if (next is null) break;
            if (next.Value - p < shortest) shortest = next.Value - p;
            previous = next;
        }
        return shortest;
    }
}

internal static class ReportRunner
{
    public static async Task<(ExportFile File, int Rows)> RunAsync(Report report, ReportContext context, DataFormat format, IDataExporter exporter,
        ReportOptions options, ILocalizationService localization, TimeProvider clock, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        int rows;
        try
        {
            rows = await report.WriteAsync(exporter, context, format, output, options.MaxRows, cancellationToken);
        }
        catch (ReportTooLargeException)
        {
            throw new SafeException(localization.Translate("Exceptions.Report.TooLarge"));
        }
        if (output.Length > options.MaxAttachmentBytes) throw new SafeException(localization.Translate("Exceptions.Report.TooLarge"));
        var extension = format == DataFormat.Xlsx ? ".xlsx" : ".csv";
        var contentType = format == DataFormat.Xlsx ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "text/csv";
        return (new ExportFile(output.ToArray(), contentType, $"{report.Name}-{clock.GetUtcNow():yyyyMMdd-HHmm}{extension}"), rows);
    }
}

/// <summary>Queued by <see cref="ReportScheduler{TContext}"/> for one occurrence of a subscription.</summary>
public sealed class ReportDeliveryJob : IBackgroundJob
{
    public Guid ScheduleId { get; set; }
    public DateTime? From { get; set; }
    public DateTime To { get; set; }
}

public sealed class ReportDeliveryHandler<TContext>(
    TContext context,
    IEnumerable<Report> reports,
    IDataExporter exporter,
    IMailService mail,
    ILocalizationService localization,
    IOptions<ReportOptions> options,
    TimeProvider clock,
    ILogger<ReportDeliveryHandler<TContext>> logger,
    IReportAccess? access = null) : IBackgroundJobHandler<ReportDeliveryJob> where TContext : DbContext
{
    public async Task ExecuteAsync(ReportDeliveryJob job, CancellationToken cancellationToken)
    {
        var schedule = await context.Set<ReportSchedule>().FirstOrDefaultAsync(s => s.Id == job.ScheduleId, cancellationToken);
        if (schedule is not { Enabled: true }) return;
        var o = options.Value;
        try
        {
            var report = reports.FirstOrDefault(r => r.Name.Equals(schedule.Report, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Report {schedule.Report} no longer exists.");
            if (access is not null && !await access.CanRunAsync(schedule.OwnerId, report, cancellationToken))
            {
                // The owner lost the right to see this data: stop, do not retry.
                schedule.Enabled = false;
                schedule.LastError = "The owner may no longer run this report.";
                await context.SaveChangesAsync(cancellationToken);
                logger.LogWarning("Report subscription {Id} disabled: owner {Owner} may no longer run {Report}", schedule.Id, schedule.OwnerId, schedule.Report);
                return;
            }

            localization.SetLocale(schedule.Language);
            var run = new ReportContext(schedule.OwnerId, job.From, job.To, schedule.ParameterMap);
            var (file, rows) = await ReportRunner.RunAsync(report, run, schedule.Format, exporter, o, localization, clock, cancellationToken);
            if (rows > 0 || o.SendEmpty)
                await mail.SendAsync(Message(schedule, report, file, job), cancellationToken);

            schedule.LastRunAt = clock.GetUtcNow().UtcDateTime;
            schedule.LastError = null;
            schedule.Failures = 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            schedule.Failures++;
            schedule.LastError = ex is SafeException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            if (schedule.LastError.Length > 1000) schedule.LastError = schedule.LastError[..1000];
            if (schedule.Failures >= o.DisableAfterFailures) schedule.Enabled = false;
            logger.LogError(ex, "Report subscription {Id} ({Report}) failed {Failures} time(s)", schedule.Id, schedule.Report, schedule.Failures);
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    private SmtpMailMessage Message(ReportSchedule schedule, Report report, ExportFile file, ReportDeliveryJob job)
    {
        var language = schedule.Language;
        var title = localization.Translate($"Reports.{report.Name}", language);
        var period = job.From is { } from ? $"{from:yyyy-MM-dd HH:mm} – {job.To:yyyy-MM-dd HH:mm} UTC" : $"{job.To:yyyy-MM-dd HH:mm} UTC";
        return new SmtpMailMessage
        {
            To = schedule.RecipientList.ToList(),
            Subject = localization.Translate("Reports.Mail.Subject", language, title, job.To.ToString("yyyy-MM-dd")),
            Body = $"<p>{WebUtility.HtmlEncode(localization.Translate("Reports.Mail.Body", language, title, period))}</p>",
            TextBody = localization.Translate("Reports.Mail.Body", language, title, period),
            Attachments = [new SmtpMailAttachment { FileName = file.FileName, Content = file.Content, ContentType = file.ContentType }]
        };
    }
}

/// <summary>Queues a delivery for every due subscription; several instances never queue the same one twice.</summary>
public sealed class ReportScheduler<TContext>(IServiceScopeFactory scopes, IOptions<ReportOptions> options, TimeProvider clock, ILogger<ReportScheduler<TContext>> logger)
    : BackgroundService where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await QueueDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Report scheduling round failed");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(options.Value.PollSeconds), clock, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One round; returns how many deliveries were queued.</summary>
    public async Task<int> QueueDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var queue = scope.ServiceProvider.GetRequiredService<IBackgroundJobQueue>();
        var due = await context.Set<ReportSchedule>().AsNoTracking()
            .Where(s => s.Enabled && s.NextRunAt <= now).OrderBy(s => s.NextRunAt).Take(100).ToListAsync(cancellationToken);

        var queued = 0;
        foreach (var schedule in due)
        {
            DateTime? next;
            try { next = CronExpression.Parse(schedule.Cron).GetNextOccurrence(now, TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone)); }
            catch (Exception ex) when (ex is FormatException or TimeZoneNotFoundException or InvalidTimeZoneException) { next = null; }
            var occurrence = schedule.NextRunAt;
            // Claim by moving NextRunAt; only the instance whose update lands queues the job.
            var claimed = await context.Set<ReportSchedule>()
                .Where(s => s.Id == schedule.Id && s.NextRunAt == occurrence)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.NextRunAt, next ?? DateTime.MaxValue).SetProperty(s => s.Enabled, next != null), cancellationToken);
            if (claimed == 0) continue;
            // Missed occurrences (downtime) become one delivery covering the whole gap.
            await queue.EnqueueAsync(new ReportDeliveryJob { ScheduleId = schedule.Id, From = schedule.LastRunAt ?? schedule.CreatedAt, To = occurrence }, cancellationToken: cancellationToken);
            queued++;
        }
        return queued;
    }
}

public static class ReportExtensions
{
    public static ModelBuilder ApplyIronNetReports(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReportSchedule>(b =>
        {
            b.ToTable("ReportSchedules");
            b.HasKey(s => s.Id);
            b.Property(s => s.Report).HasMaxLength(100).IsRequired();
            b.Property(s => s.OwnerId).HasMaxLength(200).IsRequired();
            b.Property(s => s.Recipients).HasMaxLength(4000).IsRequired();
            b.Property(s => s.Cron).HasMaxLength(100).IsRequired();
            b.Property(s => s.TimeZone).HasMaxLength(100);
            b.Property(s => s.Language).HasMaxLength(10);
            b.Property(s => s.Format).HasConversion<string>().HasMaxLength(10);
            b.Property(s => s.LastError).HasMaxLength(1000);
            b.HasIndex(s => new { s.Enabled, s.NextRunAt });
            b.HasIndex(s => s.OwnerId);
        });
        return modelBuilder;
    }

    /// <summary>
    /// Reports of <paramref name="assemblies"/>, the report service and the scheduler.
    /// Needs IronNet.BackgroundJobs (the deliveries are jobs), IronNet.DataExchange and an IMailService.
    /// </summary>
    public static IServiceCollection AddIronNetReports<TContext>(this IServiceCollection services, IConfiguration? configuration, params Assembly[] assemblies)
        where TContext : DbContext
    {
        services.AddIronNetOptions<ReportOptions>(configuration, "IronNet:Services:Reports");
        services.TryAddSingleton(TimeProvider.System);
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Report).IsAssignableFrom(t)))
            services.AddSingleton(typeof(Report), type);
        services.AddScoped<IReportService, ReportService<TContext>>();
        services.AddScoped<IBackgroundJobHandler<ReportDeliveryJob>, ReportDeliveryHandler<TContext>>();
        services.AddHostedService<ReportScheduler<TContext>>();
        return services;
    }
}
