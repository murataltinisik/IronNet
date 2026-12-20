<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Reports

## Registration

- `ModelBuilder ApplyIronNetReports(this ModelBuilder modelBuilder)`
- `IServiceCollection AddIronNetReports<TContext>(this IServiceCollection services, IConfiguration? configuration, params Assembly[] assemblies)`: Reports of `assemblies`, the report service and the scheduler. Needs IronNet.BackgroundJobs (the deliveries are jobs), IronNet.DataExchange and an IMailService.

## `IReportAccess`

Whether a subscription's owner may still receive a report. Register one that reads the user's current permissions (and that the account is active): without it, the permission is only checked when the user subscribes.

- `Task<bool> CanRunAsync(string userId, Report report, CancellationToken cancellationToken)`

## `IReportService`

- `IReadOnlyList<Report> Available()`: Reports the current user may run.
- `Task<ExportFile> RunAsync(string report, DataFormat format, IReadOnlyDictionary<string, string>? parameters = null, DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)`: Runs a report now for the current user (a download).
- `Task<ReportSchedule> ScheduleAsync(ScheduleRequest request, CancellationToken cancellationToken = default)`: Subscribes the current user; the first delivery is the next cron occurrence.
- `Task<IReadOnlyList<ReportSchedule>> SchedulesAsync(CancellationToken cancellationToken = default)`: The current user's subscriptions.
- `Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken = default)`
- `Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)`
