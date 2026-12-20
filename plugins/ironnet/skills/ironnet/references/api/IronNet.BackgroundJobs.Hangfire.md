<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.BackgroundJobs.Hangfire

## Registration

- `IServiceCollection AddIronNetHangfireJobs(this IServiceCollection services, Action<BackgroundJobBuilder>? configure = null)`: Runs IronNet jobs on Hangfire instead of the built-in worker. Hangfire itself (storage, server, dashboard) is set up by the application with AddHangfire / AddHangfireServer. Handlers and recurring jobs are declared exactly as with AddIronNetBackgroundJobs; storage choices on the builder (UseEntityFramework, UseInMemory) are ignored, Hangfire stores the jobs. services.AddHangfire(c => c.UseSqlServerStorage(connectionString)); services.AddHangfireServer(); services.AddIronNetHangfireJobs(jobs => jobs .AddHandlersFromAssembly(typeof(Program).Assembly) .AddRecurring<CleanupJob>("cleanup", "0 3 * * *"));
- `void AddOrUpdateIronNetJob<TJob>(this IRecurringJobManager manager, string id, TJob job, string cron, TimeZoneInfo? timeZone = null)`: Adds or updates a Hangfire recurring job that runs `job` with its IronNet handler. The id is the stable name of the schedule.
