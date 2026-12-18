using IronNet.Core.Options;
using System.Reflection;
using IronNet.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.BackgroundJobs;

/// <summary>Configures storage, handlers and recurring jobs inside AddIronNetBackgroundJobs.</summary>
public sealed class BackgroundJobBuilder(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>Durable storage in the application's database (requires ApplyIronNetBackgroundJobs in the model).</summary>
    public BackgroundJobBuilder UseEntityFramework<TContext>() where TContext : DbContext
    {
        Services.Replace(ServiceDescriptor.Scoped<IBackgroundJobStore, EfBackgroundJobStore<TContext>>());
        return this;
    }

    /// <summary>In-process storage (jobs are lost on restart). The default.</summary>
    public BackgroundJobBuilder UseInMemory()
    {
        Services.Replace(ServiceDescriptor.Singleton<IBackgroundJobStore, InMemoryBackgroundJobStore>());
        return this;
    }

    /// <summary>Registers every IBackgroundJobHandler&lt;T&gt; in the assembly as scoped.</summary>
    public BackgroundJobBuilder AddHandlersFromAssembly(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
        {
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IBackgroundJobHandler<>)))
                Services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, type));
        }
        return this;
    }

    /// <summary>
    /// Queues a new <typeparamref name="TJob"/> on the cron schedule
    /// <paramref name="cron"/> (e.g. "0 3 * * *"), evaluated in
    /// <paramref name="timeZone"/> (UTC when null). <paramref name="name"/>
    /// must be unique and stable: it identifies the occurrences across instances.
    /// </summary>
    public BackgroundJobBuilder AddRecurring<TJob>(string name, string cron, TimeZoneInfo? timeZone = null)
        where TJob : IBackgroundJob, new()
    {
        Services.AddSingleton(new RecurringJob
        {
            Name = name,
            Schedule = CronExpression.Parse(cron),
            Factory = () => new TJob(),
            TimeZone = timeZone ?? TimeZoneInfo.Utc
        });
        return this;
    }
}

public static class BackgroundJobExtensions
{
    /// <summary>
    /// Adds the job queue (<see cref="IBackgroundJobQueue"/>) and the worker.
    /// <example>
    /// services.AddIronNetBackgroundJobs(configuration, jobs => jobs
    ///     .UseEntityFramework&lt;AppDbContext&gt;()
    ///     .AddHandlersFromAssembly(typeof(Program).Assembly)
    ///     .AddRecurring&lt;CleanupJob&gt;("cleanup", "0 3 * * *"));
    /// </example>
    /// </summary>
    public static IServiceCollection AddIronNetBackgroundJobs(this IServiceCollection services, IConfiguration? configuration, Action<BackgroundJobBuilder> configure)
    {
        if (configuration is not null)
            services.AddIronNetOptions<BackgroundJobOptions>(configuration, "IronNet:Services:BackgroundJobs");
        else
            services.AddOptions<BackgroundJobOptions>();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IBackgroundJobStore, InMemoryBackgroundJobStore>();
        services.TryAddScoped<IBackgroundJobQueue, BackgroundJobQueue>();

        configure(new BackgroundJobBuilder(services));

        services.AddHostedService<BackgroundJobWorker>();
        return services;
    }

    /// <summary>Maps the "BackgroundJobs" table for the EF Core store. Add a migration afterwards.</summary>
    public static ModelBuilder ApplyIronNetBackgroundJobs(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BackgroundJobRecord>(builder =>
        {
            builder.ToTable("BackgroundJobs");
            builder.HasKey(j => j.Id);
            builder.Property(j => j.Type).HasMaxLength(500).IsRequired();
            builder.Property(j => j.Payload).IsRequired();
            builder.Property(j => j.LastError).HasMaxLength(4000);
            builder.HasIndex(j => new { j.CompletedAt, j.RunAt });
            builder.HasIndex(j => j.LockId);
        });
        return modelBuilder;
    }
}
